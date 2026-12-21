using Microsoft.EntityFrameworkCore;
using MonitorWorker;
using Shared.Data;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDbContextFactory<SensorDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddHostedService<Worker>();

builder.Build().Run();