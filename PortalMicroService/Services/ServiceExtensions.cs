using Common.Services;
using Common.Services.IService;
using PortalMicroService.Services.IService.v1;
using PortalMicroService.Services.v1;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using PortalMicroService.Data;
namespace PortalMicroService.Services
{
    public static class ServiceExtensions
    {
        public static IServiceCollection PortalServices(this IServiceCollection services)
        {
            services.AddHttpContextAccessor();
            services.AddHttpClient();

            RegisterMicroserviceClient(services, "TemenosClient", "MicroServiceConfig:TemenosMicroService");
            RegisterMicroserviceClient(services, "InstapayClient", "MicroServiceConfig:InstapayMicroService");
            RegisterMicroserviceClient(services, "PesonetClient", "MicroServiceConfig:PesonetMicroService");


            // Common Services
            services.AddScoped<ITransactionLogService, TransactionLogService>();
            services.AddScoped<IPortalTransactionLogService, PortalTransactionLogService>();

            // PortalMicroService Services
            services.AddScoped<IBankService, BankService>();
            services.AddScoped<IMedilinkPaymentService, MedilinkPaymentService>();

            return services;
        }

        private static void RegisterMicroserviceClient(
            IServiceCollection services,
            string clientName,
            string configSection,
            string? fallbackSection = null)
        {
            services.AddHttpClient(clientName, (sp, client) =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                string? baseUrl = config[$"{configSection}:BaseUrl"];
                string? token = config[$"{configSection}:Token"];

                if (string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(fallbackSection))
                {
                    baseUrl = config[$"{fallbackSection}:BaseUrl"];
                    token = config[$"{fallbackSection}:Token"];
                }

                if (!string.IsNullOrWhiteSpace(baseUrl))
                {
                    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
                }

                if (!string.IsNullOrWhiteSpace(token))
                {
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
                }

                client.Timeout = TimeSpan.FromMinutes(3);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            });
        }
    }
}