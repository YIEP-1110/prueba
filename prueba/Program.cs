using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using prueba.Components;
using prueba.Configuration;
using prueba.Data;
using prueba.Services;

var builder = WebApplication.CreateBuilder(args);

// NOTE: Set the connection string value in appsettings.json (ConnectionStrings:DefaultConnection)
// For Azure SQL Database put your full connection string there. It's intentionally left empty for now.

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Configure logging to console so logs are visible in the terminal / VS Output
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Information);

builder.Services.Configure<CosmosSettings>(builder.Configuration.GetSection("ConnectionStrings2"));

var cosmosSettings = builder.Configuration.GetSection("ConnectionStrings2").Get<CosmosSettings>();
var cosmosConn = cosmosSettings?.CosmosDb;

Console.WriteLine($"Directo DB: '{builder.Configuration["ConnectionStrings2:CosmosDb_Database"]}'");
Console.WriteLine($"Directo conn vacía: {string.IsNullOrWhiteSpace(builder.Configuration["ConnectionStrings2:CosmosDb"])}");

if (string.IsNullOrWhiteSpace(cosmosConn) || string.IsNullOrWhiteSpace(cosmosSettings?.CosmosDb_Database))
    throw new InvalidOperationException(
        "Falta ConnectionStrings2:CosmosDb o ConnectionStrings2:CosmosDb_Database en appsettings.json / user-secrets.");

// La cadena completa (AccountEndpoint=...;AccountKey=...;) la acepta CosmosClient directamente
builder.Services.AddSingleton(new CosmosClient(cosmosConn));
builder.Services.AddScoped<IPagosService, PagosService>();

var app = builder.Build();


// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();