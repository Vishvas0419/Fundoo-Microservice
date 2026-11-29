# K3s observability stack

This Kustomize package deploys Jaeger, Prometheus, Loki, and Grafana into the `fundoo-observability` namespace. Services are `ClusterIP`; Grafana is reached through a port-forward, so this package does not publish unauthenticated dashboards on a node or public address. Prometheus, Loki, and Grafana use PVCs and require a working default StorageClass.

## Prerequisites

- A verified `kubectl` context targeting the intended K3s cluster.
- A default StorageClass with at least 10 GiB each for Prometheus and Loki and 2 GiB for Grafana.
- A Grafana admin password stored in a Kubernetes Secret. Do not commit that Secret or its value.
- Application deployments updated with the in-cluster OTLP endpoints below. Existing application deployments are not part of this package.

Create the namespace and secret, then apply the stack:

```powershell
kubectl apply -f k8s/observability/namespace.yaml
$securePassword = Read-Host "Grafana admin password" -AsSecureString
$passwordPointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($passwordPointer)
    $encodedPassword = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($plainPassword))
    @"
apiVersion: v1
kind: Secret
metadata:
  name: fundoo-grafana-admin
  namespace: fundoo-observability
type: Opaque
data:
  password: $encodedPassword
"@ | kubectl apply -f -
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($passwordPointer)
    Remove-Variable plainPassword, encodedPassword -ErrorAction SilentlyContinue
}
kubectl apply -k k8s/observability
kubectl -n fundoo-observability rollout status deployment --timeout=5m
```

The package uses versioned container tags and `kubectl apply -k` will create ConfigMaps from the checked-in Prometheus, Loki, and Grafana configuration. Review the rendered resources first with `kubectl kustomize k8s/observability` and confirm the current context before applying.

## Connect the Fundoo services

Set these environment variables on each API deployment (Kubernetes environment-variable configuration maps `__` to `:` for .NET configuration):

```yaml
- name: OTEL_EXPORTER_OTLP_ENDPOINT
  value: http://fundoo-jaeger.fundoo-observability.svc.cluster.local:4317
- name: OpenTelemetry__MetricsEndpoint
  value: http://fundoo-prometheus.fundoo-observability.svc.cluster.local:9090/api/v1/otlp/v1/metrics
- name: OpenTelemetry__LogsEndpoint
  value: http://fundoo-loki.fundoo-observability.svc.cluster.local:3100/otlp/v1/logs
```

Roll out those application changes using the existing image and deployment process. Keep database, Kafka, JWT, SMTP, and other credentials in their existing Kubernetes Secrets.

## Open Grafana

```powershell
kubectl -n fundoo-observability port-forward service/fundoo-grafana 3000:3000
```

Open `http://localhost:3000` and sign in with username `admin` and the password used to create the Secret. Jaeger is available at `http://localhost:16686` through `kubectl port-forward service/fundoo-jaeger 16686:16686`; Prometheus and Loki can be port-forwarded to ports 9090 and 3100 for diagnostics.

This package uses single-replica local filesystem storage for a small K3s deployment. For multiple replicas, long retention, or production availability, use supported object storage and a distributed Loki/Prometheus/trace backend design before scaling.
