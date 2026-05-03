<#
.SYNOPSIS
    MoldingPara 全模块一键启动脚本。

.DESCRIPTION
    按依赖顺序启动所有服务模块：
      1. MoldingPara.Server（Blazor Server + 内嵌 MQTT Broker，端口 5007 / 1883）
      2. MoldingPara.Simulator（注塑机硬件模拟器，依赖 MQTT Broker）
      3. MoldingPara.EdgeAgent.Desktop（Avalonia 桌面 HMI，依赖 MQTT Broker）

    自动处理：
      - 清理残留进程（避免端口占用冲突）
      - 端口占用检测与释放（1883 MQTT / 5007 HTTP）
      - 按依赖顺序启动，等待上游服务就绪
      - 彩色日志输出，启动状态一目了然

.EXAMPLE
    pwsh ./start-all.ps1          # 启动所有模块
    pwsh ./start-all.ps1 -Stop    # 停止所有模块

.NOTES
    适用平台：Windows / macOS / Linux（需要 PowerShell 7+）
    作者：MoldingPara Team
#>

param(
    [switch]$Stop,          # 仅停止所有模块，不启动
    [switch]$NoBuild,       # 跳过编译，直接启动（加速调试）
    [switch]$NoHmi          # 不启动桌面 HMI（用于无显示器的服务器环境）
)

# ═══════════════════════════════════════════════════════════════════
#  配置常量
# ═══════════════════════════════════════════════════════════════════
$ProjectRoot   = $PSScriptRoot
$SrcDir        = Join-Path $ProjectRoot "src"
$LogDir        = Join-Path $ProjectRoot "logs"

# 各模块路径及编译后的可执行文件名
$Modules = @{
    Server    = @{ Path = Join-Path $SrcDir "MoldingPara.Server";                Exe = "MoldingPara.Server" }
    EdgeAgent = @{ Path = Join-Path $SrcDir "MoldingPara.EdgeAgent";             Exe = "MoldingPara.EdgeAgent" }
    Simulator = @{ Path = Join-Path $SrcDir "MoldingPara.Simulator";             Exe = "MoldingPara.Simulator" }
    Hmi       = @{ Path = Join-Path $SrcDir "MoldingPara.EdgeAgent.Desktop";     Exe = "MoldingPara.EdgeAgent.Desktop" }
}

# 需要监控的端口
$MqttPort      = 1883
$HttpPort      = 5007

# 进程名称关键字（用于查找/清理）
$ProcessKeywords = @("MoldingPara.Server", "MoldingPara.EdgeAgent", "MoldingPara.Simulator", "MoldingPara.EdgeAgent.Desktop")

# ═══════════════════════════════════════════════════════════════════
#  工具函数
# ═══════════════════════════════════════════════════════════════════

function Write-Header($text) {
    Write-Host ""
    Write-Host ("=" * 60) -ForegroundColor DarkCyan
    Write-Host "  $text" -ForegroundColor Cyan
    Write-Host ("=" * 60) -ForegroundColor DarkCyan
}

function Write-Step($text) {
    Write-Host "[*] $text" -ForegroundColor Yellow
}

function Write-Ok($text) {
    Write-Host "[OK] $text" -ForegroundColor Green
}

function Write-Err($text) {
    Write-Host "[!!] $text" -ForegroundColor Red
}

function Write-Info($text) {
    Write-Host "    $text" -ForegroundColor DarkGray
}

<#
.SYNOPSIS
    获取编译后可执行文件的完整路径。
#>
function Get-ExePath([hashtable]$Module) {
    $binDir = Join-Path $Module.Path "bin/Release/net10.0"
    if ($IsWindows) {
        return Join-Path $binDir "$($Module.Exe).exe"
    } else {
        return Join-Path $binDir $Module.Exe
    }
}

<#
.SYNOPSIS
    停止所有 MoldingPara 相关进程。
#>
function Stop-AllModules {
    Write-Step "正在停止所有 MoldingPara 进程..."
    $killed = 0

    if ($IsWindows) {
        foreach ($kw in $ProcessKeywords) {
            $procs = Get-Process | Where-Object { $_.ProcessName -like "*$kw*" } -ErrorAction SilentlyContinue
            foreach ($proc in $procs) {
                try {
                    $proc.Kill(); $proc.WaitForExit(3000)
                    Write-Info "已停止: $($proc.ProcessName) (PID $($proc.Id))"
                    $killed++
                } catch { Write-Err "无法停止 PID $($proc.Id): $_" }
            }
        }
    } else {
        # macOS/Linux: 用 pkill 直接按名称批量终止
        foreach ($kw in $ProcessKeywords) {
            $found = & pgrep -f $kw 2>$null
            if ($found) {
                & pkill -f $kw 2>$null
                $count = ($found | Measure-Object).Count
                Write-Info "已终止匹配 '$kw' 的 $count 个进程"
                $killed += $count
            }
        }
        # 额外清理 dotnet 相关子进程
        $dotnetProcs = & pgrep -f "dotnet.*MoldingPara" 2>$null
        if ($dotnetProcs) {
            & pkill -f "dotnet.*MoldingPara" 2>$null
            $killed += ($dotnetProcs | Measure-Object).Count
        }
    }

    if ($killed -eq 0) {
        Write-Info "没有发现运行中的 MoldingPara 进程"
    } else {
        Write-Ok "已停止 $killed 个进程"
    }

    Start-Sleep -Seconds 1
}

<#
.SYNOPSIS
    检查指定端口是否被占用，如果被占用则尝试释放。
#>
function Ensure-PortAvailable([int]$Port, [string]$ServiceName) {
    Write-Step "检查端口 $Port ($ServiceName)..."

    $occPid = $null
    if ($IsWindows) {
        $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
        if ($conn) { $occPid = $conn.OwningProcess }
    } else {
        $lsofResult = & lsof -ti tcp:$Port 2>$null
        if ($lsofResult) { $occPid = ($lsofResult | Select-Object -First 1).Trim() }
    }

    if (-not $occPid) {
        Write-Ok "端口 $Port 可用"
        return $true
    }

    Write-Err "端口 $Port 被 PID $occPid 占用"
    try {
        $proc = Get-Process -Id ([int]$occPid) -ErrorAction SilentlyContinue
        Write-Info "占用进程: $($proc.ProcessName) (PID $occPid)"

        # 只终止我们自己的进程或 dotnet 进程
        $isSafe = ($ProcessKeywords | Where-Object { $proc.ProcessName -like "*$_*" }) -or ($proc.ProcessName -like "*dotnet*")
        if ($isSafe) {
            Write-Step "正在终止占用进程..."
            Stop-Process -Id ([int]$occPid) -Force
            Start-Sleep -Seconds 2
            $still = & lsof -ti tcp:$Port 2>$null
            if (-not $still) {
                Write-Ok "端口 $Port 已释放"
                return $true
            }
        }
        Write-Err "端口 $Port 仍被占用，请手动处理"
        return $false
    } catch {
        Write-Err "无法获取进程信息: $_"
        return $false
    }
}

<#
.SYNOPSIS
    等待指定端口变为可连接状态（服务就绪检测）。
#>
function Wait-ForPort([int]$Port, [int]$TimeoutSeconds = 30, [string]$ServiceName = "") {
    Write-Step "等待 $ServiceName (端口 $Port) 就绪..."
    $elapsed = 0

    while ($elapsed -lt $TimeoutSeconds) {
        try {
            $client = New-Object System.Net.Sockets.TcpClient
            $client.Connect("127.0.0.1", $Port)
            $client.Close()
            Write-Ok "$ServiceName 已就绪 (${elapsed}s)"
            return $true
        } catch {
            Start-Sleep -Seconds 1
            $elapsed++
            if ($elapsed % 5 -eq 0) {
                Write-Info "仍在等待... (${elapsed}s / ${TimeoutSeconds}s)"
            }
        }
    }

    Write-Err "$ServiceName 启动超时 (${TimeoutSeconds}s)"
    return $false
}

<#
.SYNOPSIS
    启动一个模块（直接运行编译后的可执行文件）。
    所有模块统一使用编译后的 exe，不走 dotnet run，避免进程管理问题。
#>
function Start-Module([hashtable]$Module, [string]$ModuleName, [string]$LogFile) {
    Write-Step "启动 $ModuleName..."

    $exePath = Get-ExePath $Module
    if (-not (Test-Path $exePath)) {
        Write-Err "找不到可执行文件: $exePath"
        return $null
    }

    if ($IsWindows) {
        if ($LogFile) {
            $process = Start-Process -FilePath $exePath -PassThru -WindowStyle Minimized `
                -RedirectStandardOutput $LogFile -RedirectStandardError "$LogFile.err"
        } else {
            $process = Start-Process -FilePath $exePath -PassThru -WindowStyle Normal
        }
    } else {
        # macOS/Linux: 直接后台运行可执行文件
        if ($LogFile) {
            & bash -c "'$exePath' > '$LogFile' 2>&1 &"
        } else {
            & bash -c "'$exePath' &>/dev/null &"
        }
        Start-Sleep -Milliseconds 800

        # 通过 pgrep 获取实际进程
        $procName = [System.IO.Path]::GetFileName($exePath)
        $foundPid = & pgrep -fn $procName 2>$null | Select-Object -Last 1
        if ($foundPid) {
            try { $process = Get-Process -Id ([int]$foundPid) -ErrorAction SilentlyContinue } catch {}
        }
    }

    if ($process -and -not $process.HasExited) {
        Write-Ok "$ModuleName 已启动 (PID $($process.Id))"
        return $process
    } else {
        Write-Err "$ModuleName 启动失败"
        return $null
    }
}

# ═══════════════════════════════════════════════════════════════════
#  主流程
# ═══════════════════════════════════════════════════════════════════

Write-Header "MoldingPara 全模块管理脚本"
Write-Host "  项目路径: $ProjectRoot" -ForegroundColor DarkGray
Write-Host "  运行时间: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor DarkGray

# ── 仅停止模式 ──
if ($Stop) {
    Write-Header "停止所有模块"
    Stop-AllModules
    Write-Header "完成"
    exit 0
}

# ── 第1步：清理残留进程 ──
Write-Header "第1步：清理残留进程"
Stop-AllModules

# ── 第2步：检查端口可用性 ──
Write-Header "第2步：检查端口"
$mqttOk = Ensure-PortAvailable -Port $MqttPort -ServiceName "MQTT Broker"
$httpOk = Ensure-PortAvailable -Port $HttpPort -ServiceName "Blazor Server"

if (-not $mqttOk -or -not $httpOk) {
    Write-Err "关键端口不可用，无法启动。请手动清理后重试。"
    exit 1
}

# ── 第3步：编译所有项目 ──
if (-not $NoBuild) {
    Write-Header "第3步：编译项目 (Release)"

    Write-Step "编译 Server..."
    & dotnet build $Modules.Server.Path -c Release --verbosity quiet 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Err "Server 编译失败"; exit 1 }
    Write-Ok "Server 编译成功"

    Write-Step "编译 EdgeAgent..."
    & dotnet build $Modules.EdgeAgent.Path -c Release --verbosity quiet 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Err "EdgeAgent 编译失败"; exit 1 }
    Write-Ok "EdgeAgent 编译成功"

    Write-Step "编译 Simulator..."
    & dotnet build $Modules.Simulator.Path -c Release --verbosity quiet 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Err "Simulator 编译失败"; exit 1 }
    Write-Ok "Simulator 编译成功"

    if (-not $NoHmi) {
        Write-Step "编译 HMI Desktop..."
        & dotnet build $Modules.Hmi.Path -c Release --verbosity quiet 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Err "HMI 编译失败"; exit 1 }
        Write-Ok "HMI 编译成功"
    }
} else {
    Write-Header "第3步：跳过编译 (NoBuild)"
}

# ── 创建日志目录 ──
if (-not (Test-Path $LogDir)) { New-Item -ItemType Directory -Path $LogDir -Force | Out-Null }
$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"

# ── 第4步：按依赖顺序启动 ──
Write-Header "第4步：启动服务"

# 4.1 启动 Server（内嵌 MQTT Broker + Blazor Web）
$serverLog = Join-Path $LogDir "server_$timestamp.log"
$serverProc = Start-Module -Module $Modules.Server -ModuleName "Server (MQTT + Blazor)" -LogFile $serverLog

if (-not $serverProc) {
    Write-Err "Server 启动失败，中止"
    exit 1
}

# 等待 MQTT Broker 就绪（下游模块依赖此端口）
$mqttReady = Wait-ForPort -Port $MqttPort -TimeoutSeconds 30 -ServiceName "MQTT Broker"
if (-not $mqttReady) {
    Write-Err "MQTT Broker 未能在30秒内就绪，中止"
    Stop-AllModules
    exit 1
}

# 4.2 启动 EdgeAgent（质量判定服务，依赖 MQTT Broker）
$edgeLog = Join-Path $LogDir "edgeagent_$timestamp.log"
$edgeProc = Start-Module -Module $Modules.EdgeAgent -ModuleName "EdgeAgent (质量判定)" -LogFile $edgeLog

if (-not $edgeProc) { Write-Err "EdgeAgent 启动失败" }

Start-Sleep -Seconds 1

# 4.3 启动 Simulator（依赖 MQTT Broker）
$simLog = Join-Path $LogDir "simulator_$timestamp.log"
$simProc = Start-Module -Module $Modules.Simulator -ModuleName "Simulator (注塑机模拟器)" -LogFile $simLog

if (-not $simProc) { Write-Err "Simulator 启动失败" }

Start-Sleep -Seconds 2

# 4.4 启动 HMI Desktop（依赖 MQTT Broker）
if (-not $NoHmi) {
    $hmiProc = Start-Module -Module $Modules.Hmi -ModuleName "HMI Desktop (Avalonia)"
    if (-not $hmiProc) { Write-Err "HMI 启动失败" }
}

# ── 第5步：启动摘要 ──
Write-Header "启动完成"

Write-Host ""
Write-Host "  模块状态:" -ForegroundColor White
Write-Host "  +--------------------------+--------+------------------+" -ForegroundColor DarkGray
Write-Host ("  | {0,-24} | {1,-6} | {2,-16} |" -f "模块", "状态", "访问地址") -ForegroundColor White
Write-Host "  +--------------------------+--------+------------------+" -ForegroundColor DarkGray

$serverStatus = if ($serverProc -and -not $serverProc.HasExited) { "运行中" } else { "异常" }
$serverColor = if ($serverStatus -eq "运行中") { "Green" } else { "Red" }
Write-Host ("  | {0,-24} | " -f "Blazor Server") -NoNewline -ForegroundColor DarkGray
Write-Host ("{0,-6}" -f $serverStatus) -NoNewline -ForegroundColor $serverColor
Write-Host (" | {0,-16} |" -f "localhost:$HttpPort") -ForegroundColor DarkGray

Write-Host ("  | {0,-24} | " -f "MQTT Broker") -NoNewline -ForegroundColor DarkGray
Write-Host ("{0,-6}" -f $(if($mqttReady){"运行中"}else{"异常"})) -NoNewline -ForegroundColor $(if($mqttReady){"Green"}else{"Red"})
Write-Host (" | {0,-16} |" -f "localhost:$MqttPort") -ForegroundColor DarkGray

if ($edgeProc) {
    $edgeStatus = if (-not $edgeProc.HasExited) { "运行中" } else { "异常" }
    $edgeColor = if ($edgeStatus -eq "运行中") { "Green" } else { "Red" }
} else { $edgeStatus = "未启动"; $edgeColor = "Yellow" }
Write-Host ("  | {0,-24} | " -f "EdgeAgent") -NoNewline -ForegroundColor DarkGray
Write-Host ("{0,-6}" -f $edgeStatus) -NoNewline -ForegroundColor $edgeColor
Write-Host (" | {0,-16} |" -f "—") -ForegroundColor DarkGray

if ($simProc) {
    $simStatus = if (-not $simProc.HasExited) { "运行中" } else { "异常" }
    $simColor = if ($simStatus -eq "运行中") { "Green" } else { "Red" }
} else { $simStatus = "未启动"; $simColor = "Yellow" }
Write-Host ("  | {0,-24} | " -f "Simulator") -NoNewline -ForegroundColor DarkGray
Write-Host ("{0,-6}" -f $simStatus) -NoNewline -ForegroundColor $simColor
Write-Host (" | {0,-16} |" -f "—") -ForegroundColor DarkGray

if (-not $NoHmi) {
    if ($hmiProc) {
        $hmiStatus = if (-not $hmiProc.HasExited) { "运行中" } else { "异常" }
        $hmiColor = if ($hmiStatus -eq "运行中") { "Green" } else { "Red" }
    } else { $hmiStatus = "未启动"; $hmiColor = "Yellow" }
    Write-Host ("  | {0,-24} | " -f "HMI Desktop") -NoNewline -ForegroundColor DarkGray
    Write-Host ("{0,-6}" -f $hmiStatus) -NoNewline -ForegroundColor $hmiColor
    Write-Host (" | {0,-16} |" -f "GUI 窗口") -ForegroundColor DarkGray
}

Write-Host "  +--------------------------+--------+------------------+" -ForegroundColor DarkGray
Write-Host ""
Write-Host "  日志目录: $LogDir" -ForegroundColor DarkGray
Write-Host "  Blazor 看板: http://localhost:$HttpPort" -ForegroundColor Cyan
Write-Host ""
Write-Host "  停止所有模块: pwsh ./start-all.ps1 -Stop" -ForegroundColor DarkGray
Write-Host ""
