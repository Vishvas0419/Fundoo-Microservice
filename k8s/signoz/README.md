# SigNoz migration for Fundoo K3s

This package prepares the SigNoz migration without replacing or deleting the existing Jaeger, Prometheus, Loki, or Grafana resources. The `signoz` Helm chart supplies the SigNoz UI, OTLP Collector, ClickHouse, and chart-managed dependencies. The separate `k8s-infra` chart supplies Kubernetes node/pod collection. Fundoo application deployments remain in the existing `fundoo` namespace and are not recreated here.

## Current implementation and changes

- The four APIs already use `Fundoo.Observability` for ASP.NET Core and HttpClient tracing/metrics, HTTP trace propagation, service names, and Serilog. User registration and Notification consume spans already carry W3C trace context through Kafka.
- The shared OTLP exporters now allow standard per-signal endpoint overrides. `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`, `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT`, and `OTEL_EXPORTER_OTLP_LOGS_ENDPOINT` take precedence over the existing local settings. Existing console and rolling-file sinks stay enabled.
- Npgsql OpenTelemetry instrumentation is added at the repository's existing Npgsql 8.0.7 version. PostgreSQL command spans and Npgsql metrics are enabled. SQL text and connection-string-like attributes are removed before export.
- SigNoz and ClickHouse services are explicitly `ClusterIP`; both UI and Collector ingress are disabled. The chart's persistent storage remains enabled.
- Kubernetes container logs for namespace `fundoo` are excluded from the `k8s-infra` file log collector because Serilog already exports those logs to the OTLP Collector. This prevents duplicate Fundoo logs. Other selected pod logs and Kubernetes events can still be collected.

## Deployment gate: inspect the target cluster first

Run these commands from a machine with the intended K3s kubeconfig and Helm 3 configured. Confirm the current context is the Azure VM's K3s cluster before proceeding:

```bash
kubectl config current-context
kubectl get nodes -o wide
kubectl top nodes
kubectl top pods -A
kubectl get pv,pvc -A
kubectl get storageclass
kubectl get deployments,services -n fundoo
```

`kubectl top` requires Metrics Server. Record allocatable CPU/memory, current requests/usage, free disk, StorageClass behavior, and existing PVC use. SigNoz includes a stateful ClickHouse backend; do not deploy on the VM until its remaining headroom and persistent disk satisfy the official SigNoz resource plan. Configure the chart's resource requests/limits and storage class from those measured values. The current environment has no active `kubectl` context, so those measurements have not been made and these files are not deployment-approved yet.

The official chart currently publishes version `0.151.0` and `k8s-infra` version `0.17.1`. Confirm the versions still available from the official repository before installing:

```bash
helm repo add signoz https://charts.signoz.io
helm repo update
helm show chart signoz/signoz --version 0.151.0
helm show chart signoz/k8s-infra --version 0.17.1
```

Render the chart before installation and inspect the actual Service names and ports. The chart's documented default OTLP Collector endpoint for a release named `signoz` in namespace `signoz` is `signoz-otel-collector.signoz.svc.cluster.local:4318` (HTTP) or port `4317` (gRPC). Confirm that name/port in the rendered chart and again after installation; do not roll out application endpoint changes based only on this documented default.

```bash
helm template signoz signoz/signoz --namespace signoz --version 0.151.0 \
  --values k8s/signoz/signoz-values.yaml
```

After resource values are set and the rendered resources reviewed, install SigNoz:

```bash
helm upgrade --install signoz signoz/signoz --namespace signoz \
  --create-namespace --version 0.151.0 \
  --values k8s/signoz/signoz-values.yaml --wait --timeout 1h
```

Verify chart-created services before installing `k8s-infra` or changing apps:

```bash
kubectl get pods,services,endpoints,pvc -n signoz -o wide
kubectl rollout status deployment -n signoz --timeout=10m
kubectl get services -n signoz -o yaml
```

Once the actual Collector Service is confirmed, update `otelCollectorEndpoint` in `k8s/signoz/k8s-infra-values.yaml` if the rendered name differs, then render and install the infrastructure chart:

```bash
helm template fundoo-k8s-infra signoz/k8s-infra --namespace signoz \
  --version 0.17.1 --values k8s/signoz/k8s-infra-values.yaml
helm upgrade --install fundoo-k8s-infra signoz/k8s-infra \
  --namespace signoz --version 0.17.1 \
  --values k8s/signoz/k8s-infra-values.yaml --wait --timeout 15m
kubectl get pods,services,daemonsets,deployments -n signoz -o wide
```

## Fundoo application OTLP settings

After confirming the Collector's generated Service, merge these environment variables into the **existing** Gateway, User, Notes, and Notification Deployments in namespace `fundoo`. Keep the existing environment variables, probes, health endpoints, image names, and secrets intact.

```yaml
- name: OTEL_EXPORTER_OTLP_TRACES_ENDPOINT
  value: http://signoz-otel-collector.signoz.svc.cluster.local:4317
- name: OTEL_EXPORTER_OTLP_PROTOCOL
  value: grpc
- name: OTEL_EXPORTER_OTLP_METRICS_ENDPOINT
  value: http://signoz-otel-collector.signoz.svc.cluster.local:4318/v1/metrics
- name: OTEL_EXPORTER_OTLP_LOGS_ENDPOINT
  value: http://signoz-otel-collector.signoz.svc.cluster.local:4318/v1/logs
```

Use the verified host in all three signal-specific endpoints. The HTTP exporters need their signal paths; the trace endpoint uses the chart's gRPC receiver. No application Deployment YAML exists in this checkout, so the environment entries are documented here rather than applied to guessed resource names.

## Access and validation

Keep the SigNoz UI private and use port-forwarding for access:

```bash
kubectl port-forward -n signoz service/signoz 8080:8080
curl --fail http://localhost:8080/api/v1/health
```

Expected health response: `{"status":"ok"}`. Check chart resources, PVCs, events, and logs:

```bash
kubectl get pods,pvc,services,endpoints -n signoz -o wide
kubectl describe pods -n signoz
kubectl get events -n signoz --sort-by=.lastTimestamp
kubectl logs -n signoz deployment/signoz-otel-collector --all-containers
```

For app migration, first update one service in a non-production/test environment, generate requests, and verify traces, HTTP/Npgsql metrics, Serilog logs, and service names in SigNoz. Repeat for the other three services and validate W3C HTTP and Kafka propagation. Then validate Kubernetes node/pod metrics, restart counts, events, and log-to-trace correlation. Do not retire any old backend until all those checks pass.

## Dashboard and alert acceptance checklist

Create these in SigNoz after telemetry is flowing. Use the service names emitted by the four applications and the metric names/attributes actually visible in SigNoz; do not copy guessed query names from another deployment.

1. **Fundoo service health** — request rate, 4xx/5xx rate, average and P95/P99 duration, and availability, grouped by service.
2. **Service comparison** — the same request volume, latency, 4xx, 5xx, and failure panels split by Gateway, User, Notes, and Notification.
3. **Kubernetes health** — node and pod CPU/memory, readiness/availability, restart counts, and namespace/deployment filters.
4. **Kafka and notifications** — existing publish/consume spans and processing duration/failures; message throughput panels require Kafka metrics, which are not currently instrumented by this integration.

Configure alert rules for elevated 5xx/error rate, sustained P95 latency, missing service telemetry or unavailable pods, excessive restarts, and high CPU/memory. Set evaluation windows and thresholds only after observing normal Fundoo traffic and the VM's resource baseline. Record the chosen values and the reason for each threshold alongside the dashboard.

## Collective validation and presentation flow

Run this only after a test environment has the cluster deployment, verified Collector endpoint, and all four applications configured. It is a manual procedure; this repository has not run it against a live cluster.

1. In SigNoz, open **Traces** and send one request through the Gateway that reaches Notes. Confirm a single trace includes the Gateway and downstream service spans, one propagated trace ID, and useful status/duration data.
2. Open the trace's correlated **Logs** and confirm service name, timestamp, severity, TraceId, SpanId, and CorrelationId where available. Check that no SQL text or credentials are exposed.
3. Open **Metrics** and generate a small batch of requests to each service. Confirm request counts/rates, latency distributions, and status/error dimensions are separated by service.
4. Trigger a safe, controlled downstream failure and delay in a test environment. Confirm the failed/slow span and its logs share the trace ID. Restore the dependency immediately afterward.
5. Open the Kubernetes dashboard and verify nodes, pods, CPU/memory, restarts, and readiness. Check that the `fundoo` application logs are not duplicated by both Serilog OTLP and the `k8s-infra` file collector.
6. Review alert evaluations and dashboard panels, then repeat the trace/log/metric checks for Gateway, User, Notes, and Notification. Save screenshots or trace links as evidence before retiring any old backend.

For an interviewer walkthrough, present the architecture and the four dashboards first, then demonstrate one Gateway-to-Notes trace, its matching structured log, service-level request/latency metrics, and the Kubernetes health view. Explain that Jaeger, Prometheus, Loki, and Grafana remain during the migration window and are retired only after this evidence passes.

## Existing resources retained

| Resource | Migration decision |
| --- | --- |
| Jaeger | Retain until SigNoz traces and cross-service correlation pass. |
| Prometheus | Retain until SigNoz metrics and Kubernetes collection pass; it may remain useful for existing scrape consumers. |
| Loki | Retain until SigNoz logs and trace correlation pass. |
| Grafana | Retain until SigNoz dashboards and alerts cover existing views. |
| Fundoo application Deployments/Services | Preserve; only merge OTLP environment settings after the Collector address is confirmed. |

Dashboard definitions and alert thresholds should be created after representative Fundoo telemetry establishes normal request volume, latency, and failure rates. Thresholds are intentionally not guessed in this package. Existing Grafana dashboard files remain available during migration.

## Current limitations

- This workspace has no active K3s context, Helm executable, or Azure CLI. Cluster resources, storage, and existing service endpoints could not be inspected, and no SigNoz resources were installed.
- No Fundoo Deployment YAML is present in this checkout. Live workload names and env patches must be read from the authenticated cluster before changing them.
- The current user/notes repositories use PostgreSQL and the shared instrumentation captures Npgsql spans. Redis and Kafka throughput metrics are not yet wired into the shared metrics pipeline; Kafka trace spans already exist. Confirm a specific metric requirement before adding further instrumentation.
- Dashboard and alert provisioning is a post-ingestion step and has not been represented as completed without live telemetry.
