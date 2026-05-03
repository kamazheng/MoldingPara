using MoldingPara.Infrastructure.SignalR;
using MoldingPara.Server.Components;
using MoldingPara.Server.Hubs;
using MoldingPara.Server.Services;

// ── 中心服务器应用程序入口点 ───────────────────────────────────────────────────
// 创建 ASP.NET Core Web 应用程序 Builder，负责服务注册和中间件配置。
var builder = WebApplication.CreateBuilder(args);

// ── Blazor Server 组件注册 ─────────────────────────────────────────────────────
// AddRazorComponents 支持 Blazor 组件渲染（服务器端交互模式）
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(); // 启用交互式服务器渲染（通过 WebSocket 保持组件状态）

// ── SignalR 注册 ───────────────────────────────────────────────────────────────
builder.Services.AddSignalR(options =>
{
    // 最大消息体积：1MB，支持型腔压力原始曲线数据传输（通常 < 50KB，此设置有充裕余量）
    options.MaximumReceiveMessageSize = 1024 * 1024; // 1MB
    // 开发环境启用详细错误信息（便于调试），生产环境关闭（避免泄露内部信息）
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

// ── REST API 控制器注册 ────────────────────────────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer(); // 支持 API 文档自动发现（配合 Swagger）

// ── 业务服务注册（单例，整个 Server 进程共享） ──────────────────────────────────
// 机器状态内存注册表：维护所有注塑机的实时状态，线程安全
builder.Services.AddSingleton<MachineRegistry>();
// 注射周期数据环形缓冲区：保存每台机器最近 200 条周期数据，线程安全
builder.Services.AddSingleton<CycleStore>();

// ── MQTT 数据接入后台服务 ──────────────────────────────────────────────────────
// MqttIngestionService 作为后台服务运行，负责接收边缘代理发来的 MQTT 消息，
// 更新状态注册表并通过 SignalR 推送到前端。
builder.Services.AddHostedService<MqttIngestionService>();

// ── CORS 跨域配置（开发环境）────────────────────────────────────────────────────
// 允许所有来源的 API 请求，方便本地前端（如 Vite 开发服务器）调试
// 注意：生产环境应配置具体的允许来源列表
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// ── 监听端口配置 ──────────────────────────────────────────────────────────────
// 直接运行可执行文件时 launchSettings.json 不生效，需在代码中指定端口。
// 命令行参数 --urls 优先；未指定时默认监听 5007。
if (!args.Any(a => a.StartsWith("--urls")))
{
    builder.WebHost.UseUrls("http://localhost:5007");
}

// ── 构建 Web 应用 ──────────────────────────────────────────────────────────────
var app = builder.Build();

// ── 中间件管线配置 ─────────────────────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
{
    // 生产环境：使用统一错误处理页，隐藏详细错误信息
    app.UseExceptionHandler("/Error");
    // 启用 HSTS（HTTP Strict Transport Security），强制客户端使用 HTTPS
    app.UseHsts();
}

app.UseHttpsRedirection(); // HTTP → HTTPS 重定向
app.UseStaticFiles();      // 提供 wwwroot 静态文件（CSS/JS/图片）
app.UseAntiforgery();      // 防止 CSRF 攻击（Blazor 表单需要）
app.UseCors();             // 启用上方配置的 CORS 策略

// ── 路由配置 ───────────────────────────────────────────────────────────────────
// REST API 控制器路由（自动映射 [Route] 特性定义的路径）
app.MapControllers();

// SignalR Hub 路由：客户端通过 WebSocket 连接到 /machinehub
app.MapHub<MachineHub>("/machinehub");

// Blazor 组件路由（处理服务器端渲染的 .razor 页面）
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// ── 启动应用 ───────────────────────────────────────────────────────────────────
// 开始监听 HTTP 请求，同时启动所有 BackgroundService（含 MqttIngestionService）
app.Run();
