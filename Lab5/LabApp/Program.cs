using LabApp.Api;
using LabApp.Core;
using LabApp.Core.Networks;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5000");

// Заготовленные таблицы графов лежат в папке Data рядом с проектом.
builder.Services.AddSingleton<IGraphStore>(sp =>
    new FileSystemGraphStore(Path.Combine(
        sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "Data")));

// Заготовленные транспортные сети (задание 2) — в папке Data/Networks.
builder.Services.AddSingleton<INetworkStore>(sp =>
    new FileSystemGraphStore(Path.Combine(
        sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "Data", "Networks")));

var app = builder.Build();

app.UseDefaultFiles();
// no-cache: браузер всегда перепроверяет статику, поэтому после правок
// app.js / styles.css не нужно чистить кэш — обычного обновления страницы достаточно.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
        ctx.Context.Response.Headers.CacheControl = "no-cache, must-revalidate"
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", utc = DateTimeOffset.UtcNow }));

app.MapGraphEndpoints();

app.MapNetworkEndpoints();

app.MapMstEndpoints();

app.MapSpEndpoints();

app.Run();

public partial class Program { }
