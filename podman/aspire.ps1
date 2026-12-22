# Starts (or creates) the Aspire dashboard container that shows the traces, metrics and logs of WingBuildHandbook.
# UI: http://localhost:18888 (no login)  OTLP/gRPC: localhost:4317 (container port 18889)
# Then run the app with the endpoint set, in the same shell:
#   $env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"
#   dotnet run --project src/WingBuildHandbook.Cli -- chat
# Telemetry is off while OTEL_EXPORTER_OTLP_ENDPOINT is not set. Nothing is stored: restarting the container clears the dashboard.
podman info *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Error "Podman is not reachable. On Windows start the VM first: podman machine start (first time: podman machine init)."
    exit 1
}

$existing = podman ps -a --filter "name=^aspire-dashboard$" --format "{{.Names}}"
if ($existing -eq "aspire-dashboard") {
    podman start aspire-dashboard | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman start aspire-dashboard failed."; exit 1 }
    Write-Host "aspire-dashboard container started"
} else {
    # Anonymous access is fine here: both ports are published on this machine only.
    podman run -d --name aspire-dashboard -p 127.0.0.1:18888:18888 -p 127.0.0.1:4317:18889 `
        -e ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true mcr.microsoft.com/dotnet/aspire-dashboard:latest | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman run failed."; exit 1 }
    Write-Host "aspire-dashboard container created and started"
}
podman ps --filter "name=^aspire-dashboard$"
Write-Host "Dashboard: http://localhost:18888   OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317"
