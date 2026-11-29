using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Fundoo.Observability;
//manages tracing
//Traces are exported using OTLP gRPC to http://localhost:14317
public static class FundooTracingServiceCollectionExtensions
{
    public static IServiceCollection AddFundooTracing(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName)
    {
        var traceEndpoint = Environment.GetEnvironmentVariable(
            "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT");
        if (string.IsNullOrWhiteSpace(traceEndpoint))
        {
            traceEndpoint = configuration["OpenTelemetry:OtlpEndpoint"];
        }

        var metricsEndpoint = Environment.GetEnvironmentVariable(
            "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT");
        if (string.IsNullOrWhiteSpace(metricsEndpoint))
        {
            metricsEndpoint = configuration["OpenTelemetry:MetricsEndpoint"];
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            //tracing config
            .WithTracing(tracing =>
            {
                tracing
                .AddSource(FundooTelemetry.ActivitySourceName)
                .AddNpgsql()
                .AddAspNetCoreInstrumentation()//create spans for incoming API requests. 
                .AddHttpClientInstrumentation() //create spans for outgoing HTTP calls
                .AddProcessor(new SensitiveTelemetryActivityProcessor());

                // Do not let the SDK fall back to its default OTLP endpoint
                // (4317), which may be an unrelated local backend such as Jaeger.
                if (!string.IsNullOrWhiteSpace(traceEndpoint))
                {
                    tracing.AddOtlpExporter(options =>
                    {
                        options.Endpoint = new Uri(traceEndpoint);
                        options.Protocol = OtlpExportProtocol.Grpc;
                    });
                }
            })
            //metrics config
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter("Npgsql")
                    .AddAspNetCoreInstrumentation() 
                    .AddHttpClientInstrumentation() 
                    .AddRuntimeInstrumentation();

                if (!string.IsNullOrWhiteSpace(metricsEndpoint))
                {
                    //Metrics are exported using OTLP
                    metrics.AddOtlpExporter((exporterOptions, readerOptions) =>
                    {
                        exporterOptions.Endpoint = new Uri(metricsEndpoint);
                        exporterOptions.Protocol = OtlpExportProtocol.HttpProtobuf;
                        readerOptions.PeriodicExportingMetricReaderOptions
                            .ExportIntervalMilliseconds = 15000;
                    });
                }
            });

        return services;
    }
}
