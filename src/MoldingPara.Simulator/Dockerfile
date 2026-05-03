FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/MoldingPara.Simulator/MoldingPara.Simulator.csproj", "src/MoldingPara.Simulator/"]
RUN dotnet restore "src/MoldingPara.Simulator/MoldingPara.Simulator.csproj"
COPY . .
RUN dotnet build "src/MoldingPara.Simulator/MoldingPara.Simulator.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/MoldingPara.Simulator/MoldingPara.Simulator.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MoldingPara.Simulator.dll"]
