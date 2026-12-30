FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Chép file .csproj trước rồi restore, để Docker tái sử dụng cache khi chỉ sửa code
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Shared.Data/Shared.Data.csproj src/Shared.Data/
COPY src/SensorApi/SensorApi.csproj src/SensorApi/
RUN dotnet restore src/SensorApi/SensorApi.csproj
COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Shared.Data/ src/Shared.Data/
COPY src/SensorApi/ src/SensorApi/
RUN dotnet publish src/SensorApi/SensorApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SensorApi.dll"]