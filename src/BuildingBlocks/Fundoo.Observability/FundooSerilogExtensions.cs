using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Sinks.OpenTelemetry;

namespace Fundoo.Observability;

public static class FundooSerilogExtensions
{
    //adds the Serilog OTLP
    public static LoggerConfiguration WriteToFundooOtlp(
        this LoggerConfiguration loggerConfiguration,
        IConfiguration configuration,
        string serviceName)
    {
        var endpoint = Environment.GetEnvironmentVariable(
            "OTEL_EXPORTER_OTLP_LOGS_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            endpoint = configuration["OpenTelemetry:LogsEndpoint"];
        }

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return loggerConfiguration;
        }
        //writing telemetry data to logs
        return loggerConfiguration.WriteTo.Logger(sinkConfiguration =>
            sinkConfiguration
                .Filter.ByExcluding(logEvent => logEvent.Exception is not null)
                .WriteTo.OpenTelemetry(options =>
            {
                options.Endpoint = endpoint;
                options.Protocol = OtlpProtocol.HttpProtobuf;
                options.ResourceAttributes = new Dictionary<string, object>
                {
                    ["service.name"] = serviceName
                };
                options.OnBeginSuppressInstrumentation =
                    OpenTelemetry.SuppressInstrumentationScope.Begin;
            }));
    }
}
