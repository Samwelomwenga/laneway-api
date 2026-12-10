using System.Reflection;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;

namespace Laneway.Api;

public static class TelemetryPipeline
{
    public const string OtlpEndpoint = "OTEL_EXPORTER_OTLP_ENDPOINT";

    private const string RuntimeMeter = "System.Runtime";

    // See ADR 0011.
    public static WebApplicationBuilder AddTelemetry(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.ClearProviders();
        builder.Services.AddTraceBoundary();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSerilog(
            (services, logger) => logger
                .ReadFrom.Configuration(services.GetRequiredService<IConfiguration>())
                .Enrich.With<RequestScopeScrub>()
                .Enrich.With(new CategoryClientIp(services.GetRequiredService<IHttpContextAccessor>())),
            preserveStaticLogger: true,
            writeToProviders: true);

        var version = typeof(TelemetryPipeline).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddAttributes([new("service.version", version ?? "unknown")])
                .AddEnvironmentVariableDetector())
            .WithLogging(configureBuilder: null, configureOptions: options => options.IncludeScopes = true)
            .WithTracing(tracing => tracing
                .SetSampler(ParentlessClientDrop.Create())
                .AddSource(WorkerSpans.Sources)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddProcessor<ProbeTraceDrop>()
                .AddProcessor<SpanScrub>())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(AuthMeter.Name, DenialMeter.Name, MessageMeter.Name, RuntimeMeter));

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpoint]))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }
}
