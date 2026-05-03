FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
EXPOSE 443

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/MoldingPara.Server/MoldingPara.Server.csproj", "src/MoldingPara.Server/"]
COPY ["src/MoldingPara.Domain/MoldingPara.Domain.csproj", "src/MoldingPara.Domain/"]
COPY ["src/MoldingPara.Shared/MoldingPara.Shared.csproj", "src/MoldingPara.Shared/"]
COPY ["src/MoldingPara.Infrastructure/MoldingPara.Infrastructure.csproj", "src/MoldingPara.Infrastructure/"]
RUN dotnet restore "src/MoldingPara.Server/MoldingPara.Server.csproj"
COPY . .
RUN dotnet build "src/MoldingPara.Server/MoldingPara.Server.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/MoldingPara.Server/MoldingPara.Server.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MoldingPara.Server.dll"]
