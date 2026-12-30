FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/DashboardClient/DashboardClient.csproj src/DashboardClient/
RUN dotnet restore src/DashboardClient/DashboardClient.csproj
COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/DashboardClient/ src/DashboardClient/
RUN dotnet publish src/DashboardClient/DashboardClient.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "DashboardClient.dll"]