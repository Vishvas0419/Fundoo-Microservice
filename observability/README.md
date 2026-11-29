# Local observability

The root `docker-compose.yml` starts the local telemetry backends alongside the existing Kafka broker. The observability services bind to loopback so their UIs and ingestion ports are available only from this machine.

## Start and stop

From the repository root:

```powershell
docker compose up -d jaeger prometheus loki grafana
docker compose ps
```

To stop the stack while keeping collected data:

```powershell
docker compose down
```

To remove the local telemetry data volumes as well, use `docker compose down -v` only when you intend to erase the collected data.

## Endpoints

| Service | Local URL / port | Purpose |
| --- | --- | --- |
| Grafana | http://localhost:3000 | Fundoo overview dashboard; local default login is `admin` / `admin` |
| Jaeger | http://localhost:16686 | Distributed traces |
| Prometheus | http://localhost:9090 | OTLP metrics receiver and metric queries |
| Loki | http://localhost:3100 | OTLP log ingestion and log queries |
| OTLP gRPC | localhost:4317 | Trace export from the .NET services |

The .NET APIs read metrics and log endpoints from their `OpenTelemetry` settings. Traces use the standard OTLP exporter endpoint; locally its default is `http://localhost:4317`. Override endpoints with the standard `OTEL_EXPORTER_OTLP_ENDPOINT` environment variable or the corresponding app configuration where supported.

## Run the APIs

Start the required application dependencies first. Kafka is included in the root Compose file; PostgreSQL and Redis are configured separately by the services and are not created by this observability stack. Keep database credentials in .NET user secrets or environment variables.

Run the APIs from the repository root in separate terminals:

```powershell
dotnet run --project src/Services/User/Fundoo.User.Api
dotnet run --project src/Services/Notes/Fundoo.Notes.Api
dotnet run --project src/Services/Notification/Fundoo.Notification.Api
```

The Gateway is also instrumented and can be started with:

```powershell
dotnet run --project src/ApiGateway/Fundoo.ApiGateway
```

Use the actual project launch profiles and configured service endpoints if they differ on your machine. A service should appear in Jaeger after it handles a request. Metrics and logs appear after the respective exporter sends its first batch; the Prometheus and Loki sources are already provisioned in Grafana.

## Dashboard and privacy

Grafana provisions the `Fundoo Overview` dashboard from `grafana/provisioning/dashboards/fundoo-overview.json`. It shows request rate, p95 latency, server error ratio, active requests, and logs. Loki log entries expose a `trace_id` link to the matching Jaeger trace when one is present.

Instrumentation avoids recording request bodies and credentials. HTTP spans remove raw URL path/query and user-agent values, while retaining route templates and standard status/duration measurements. Application failure events retain the operation, exception type, and trace ID without exporting exception messages or stack traces.
