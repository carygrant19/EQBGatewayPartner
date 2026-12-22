using Common.Handlers;
using Common.Services;
using Common.Services.IService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;
using Serilog;
using System.Text;
using casaV1 = Temenos.API.Services.v1.casa;
using icasaV1 = Temenos.API.Services.IService.v1.casa;
using iloansV1 = Temenos.API.Services.IService.v1.loans;
using loansV1 = Temenos.API.Services.v1.loans;

var basePath = AppContext.BaseDirectory;
var logFilePath = Path.Combine(basePath, "Logs", "TemenosService-.txt");

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Logger Configuration
    Log.Logger = new LoggerConfiguration()
        .MinimumLevel.Information()
        .WriteTo.Console()
        .WriteTo.File(
            logFilePath,
            rollingInterval: RollingInterval.Day,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
        .CreateLogger();

    Log.Information("Starting Temenos Microservice...");
    builder.Host.UseSerilog();

    // Extend Kestrel and request timeouts for long-running queries
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(20);
        options.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(5);
    });

    builder.Services.AddRequestTimeouts(options =>
    {
        options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromMinutes(20)
        };
    });

    // CORS Configuration
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("CorsPolicy", policy =>
            policy.SetIsOriginAllowed(_ => true)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials());
    });

    // OpenTelemetry Tracing Configuration
    builder.Services.AddOpenTelemetry()
        .WithTracing(tracing =>
        {
            tracing
                .SetResourceBuilder(
                    ResourceBuilder.CreateDefault()
                        .AddService(serviceName: "Temenos.Microservice", serviceVersion: "1.0.0"));

            tracing.AddAspNetCoreInstrumentation(options => options.RecordException = true);
            tracing.AddHttpClientInstrumentation();

            tracing.AddOtlpExporter(options =>
            {
                options.Endpoint = new Uri("http://localhost:4317");
                options.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.Grpc;
            });
        });

    // JWT Authentication
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["JWT:Secret"]!)),
                ValidAudience = builder.Configuration["JWT:Audience"],
                ValidIssuer = builder.Configuration["JWT:Issuer"],
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
        });

    // Service Dependency Injection
    builder.Services.AddScoped<icasaV1.ITransactionService, casaV1.TransactionService>();
    builder.Services.AddScoped<icasaV1.IAccountService, casaV1.AccountService>();
    builder.Services.AddScoped<iloansV1.IAccountService, loansV1.AccountService>();
    builder.Services.AddHttpContextAccessor();

    builder.Services.AddOutboundTransactionLogging();

    builder.Services.AddHttpClient("ExternalClient")
        .AddHttpMessageHandler<OutboundLoggingHandler>();

    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer((document, context, cancellationToken) =>
        {
            document.Info.Title = "Temenos MicroService API";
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
    builder.Services.AddHealthChecks();

    var app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapScalarApiReference(options =>
        {
            options.WithTitle("Temenos MicroService API Reference")
                   .WithTheme(ScalarTheme.Purple);
        });
    }

    app.UseHealthChecks("/health");
    app.UseHttpsRedirection();

    // Middleware Pipeline Order
    app.UseCors("CorsPolicy");
    app.UseRequestTimeouts();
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