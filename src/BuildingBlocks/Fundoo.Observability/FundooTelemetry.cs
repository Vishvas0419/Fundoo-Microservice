using System.Diagnostics;

namespace Fundoo.Observability;

public static class FundooTelemetry
{
    public const string ActivitySourceName = "Fundoo";

    public static readonly ActivitySource ActivitySource =
        new(ActivitySourceName);
}
