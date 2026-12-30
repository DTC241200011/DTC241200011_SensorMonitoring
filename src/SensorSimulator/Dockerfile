FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/SensorSimulator/SensorSimulator.csproj src/SensorSimulator/
RUN dotnet restore src/SensorSimulator/SensorSimulator.csproj
COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/SensorSimulator/ src/SensorSimulator/
RUN dotnet publish src/SensorSimulator/SensorSimulator.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SensorSimulator.dll"]