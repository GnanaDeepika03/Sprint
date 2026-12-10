using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UCEMS.Core.Extensions;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

builder.Services
    .AddApplicationInsightsTelemetryWorkerService()
    .ConfigureFunctionsApplicationInsights();

// Same DbContext and enrollment rules as the web app.
// Authenticates to Azure SQL via ConnectionStrings:DefaultConnection (least-privilege SQL user stored in Key Vault
// via Vault Access Policy or App Settings) and protects endpoints with Function keys (x-functions-key).
// No Azure RBAC / IAM role assignments are required. Do not set Blob:ConnectionString or Blob:ServiceUri here;
// the Function never accesses Blob Storage directly.
builder.Services.AddUcemsCore(builder.Configuration);

builder.Build().Run();
