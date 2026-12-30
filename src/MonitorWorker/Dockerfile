FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Shared.Data/Shared.Data.csproj src/Shared.Data/
COPY src/MonitorWorker/MonitorWorker.csproj src/MonitorWorker/
RUN dotnet restore src/MonitorWorker/MonitorWorker.csproj
COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Shared.Data/ src/Shared.Data/
COPY src/MonitorWorker/ src/MonitorWorker/
RUN dotnet publish src/MonitorWorker/MonitorWorker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "MonitorWorker.dll"]