using Common.Handlers;
using Common.Services;
using Common.Services.IService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Pesonet.API.Services;
using Pesonet.API.Services.IService;
using Scalar.AspNetCore;
using Serilog;
using System.Security.Cryptography.X509Certificates;
using System.Text;

var basePath = AppContext.BaseDirectory;
var logFilePath = Path.Combine(basePath, "Logs", "PesonetService-.txt");

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("CorsPolicy", builder =>
            builder.AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials()
            .Build());
    });

    Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File(logFilePath,
        rollingInterval: RollingInterval.Day,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

    Log.Information("Starting Pesonet Microservice...");

    builder.Host.UseSerilog();

    // Shared logging + HttpClient with mTLS cert & OutboundLoggingHandler
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ITransactionLogService, TransactionLogService>();
    builder.Services.AddTransient<OutboundLoggingHandler>();

    builder.Services.AddHttpClient("PesonetClient", client =>
    {
        client.Timeout = Timeout.InfiniteTimeSpan;
    })
    .ConfigurePrimaryHttpMessageHandler(sp =>
    {
        var config = sp.GetRequiredService<IConfiguration>();
        string certRelativePath = config["Config:CertFilePath"]!;
        string certPath = Path.Combine(AppContext.BaseDirectory, certRelativePath);
        string certPassword = $"{config["Config:CertPassword"]!}";

        if (!File.Exists(certPath))
        {
            throw new FileNotFoundException($"PESONet SSL certificate not found: {certPath}", certPath);
        }

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true,
            ClientCertificateOptions = ClientCertificateOption.Manual
        };

        X509Certificate2Collection certificates = X509CertificateLoader.LoadPkcs12CollectionFromFile(
            certPath,
            certPassword,
            X509KeyStorageFlags.DefaultKeySet | X509KeyStorageFlags.PersistKeySet);

        handler.ClientCertificates.AddRange(certificates);
        return handler;
    })
    .AddHttpMessageHandler<OutboundLoggingHandler>();

    // JWT Bearer Authentication
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JWT:Issuer"],
            ValidAudience = builder.Configuration["JWT:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["JWT:Secret"]!))
        };
    });
    builder.Services.AddAuthorization();

    //builder.Services.AddScoped<IAuthenticateService, AuthenticateService>();
    builder.Services.AddScoped<ITransactionService, TransactionService>();
    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer((document, context, cancellationToken) =>
        {
            document.Info.Title = "Pesonet MicroService API";
            document.Info.Version = "v1";

            var securityScheme = new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Description = "Enter JWT Bearer token",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            };

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["Bearer"] = securityScheme;

            return Task.CompletedTask;
        });
    });

    builder.Services.AddOpenTelemetry()
        .WithTracing(tracing =>
        {
            tracing
                .SetResourceBuilder(
                    ResourceBuilder.CreateDefault()
                        .AddService(serviceName: "Pesonet.API", serviceVersion: "1.0.0"))
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.RecordException = true;
                })
                .AddHttpClientInstrumentation()
                .AddSqlClientInstrumentation(options =>
                {
                    options.RecordException = true;
                })
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = new Uri("http://localhost:4317");
                    options.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.Grpc;
                });
        });

    builder.Services.AddHealthChecks();

    var app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapScalarApiReference(options =>
        {
            options.WithTitle("Pesonet MicroService API Reference")
                   .WithTheme(ScalarTheme.Purple);
        });
    }

    app.UseHealthChecks("/health");

    app.UseHttpsRedirection();

    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Microservice terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}