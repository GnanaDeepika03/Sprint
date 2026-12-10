using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using UCEMS.Core.Data;
using UCEMS.Core.Services;
using UCEMS.Core.Services.Dispatchers;
using UCEMS.Core.Services.Interfaces;

namespace UCEMS.Core.Extensions;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <see cref="ApplicationDbContext"/> and all UCEMS domain services. Shared by the MVC app and the Azure Function.
    /// Uses Azure Blob dispatch when <c>Blob:ConnectionString</c> or <c>Blob:ServiceUri</c> is set; otherwise uses local storage with immediate processing.
    /// </summary>
    /// <param name="services">The service collection to add to.</param>
    /// <param name="config">Configuration providing <c>ConnectionStrings:DefaultConnection</c> and the optional <c>Blob:ConnectionString</c> or <c>Blob:ServiceUri</c>.</param>
    /// <returns>The same <paramref name="services"/> instance, for chaining.</returns>
    public static IServiceCollection AddUcemsCore(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(config.GetConnectionString("DefaultConnection")));

        // Core domain services (Scoped per request / per Function invocation)
        services.AddScoped<IAcademicTermService, AcademicTermService>();
        services.AddScoped<ICourseCatalogService, CourseCatalogService>();
        services.AddScoped<IEnrollmentEligibilityService, EnrollmentEligibilityService>();
        services.AddScoped<IEnrollmentService, EnrollmentService>();
        services.AddScoped<IEnrollmentReviewService, EnrollmentReviewService>();
        services.AddScoped<IReportingService, ReportingService>();
        services.AddScoped<IStudentIdGenerator, StudentIdGenerator>();

        // Automatically switches between Local and Azure based on Blob:ConnectionString or Blob:ServiceUri.
        // Prefers Blob:ConnectionString (works under Contributor-only subscriptions without IAM RBAC role assignments);
        // falls back to Blob:ServiceUri + DefaultAzureCredential when RBAC is available.
        var blobConnectionString = config["Blob:ConnectionString"];
        var blobServiceUri = config["Blob:ServiceUri"];
        var useAzureBlob = !string.IsNullOrWhiteSpace(blobConnectionString)
            || !string.IsNullOrWhiteSpace(blobServiceUri);
        if (useAzureBlob)
        {
            if (!string.IsNullOrWhiteSpace(blobConnectionString))
            {
                services.AddSingleton(_ => new BlobServiceClient(blobConnectionString));
            }
            else
            {
                services.AddSingleton(_ => new BlobServiceClient(new Uri(blobServiceUri!), new DefaultAzureCredential()));
            }

            services.AddScoped<IBlobStorageService, AzureBlobStorageService>();
            services.AddScoped<IEnrollmentDispatcher, AzureBlobEnrollmentDispatcher>();
        }
        else
        {
            services.AddScoped<IBlobStorageService, LocalStubBlobStorageService>();
            services.AddScoped<IEnrollmentDispatcher, LocalImmediateEnrollmentDispatcher>();
        }

        return services;
    }
}