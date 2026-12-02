# Starts (or creates) the local Qdrant container used by WingBuildHandbook.
# REST: http://localhost:6333  gRPC: localhost:6334  Data: named volume qdrant_storage
$existing = podman ps -a --filter "name=^qdrant$" --format "{{.Names}}"
if ($existing -eq "qdrant") {
    podman start qdrant | Out-Null
    Write-Host "qdrant container started"
} else {
    podman run -d --name qdrant -p 6333:6333 -p 6334:6334 -v qdrant_storage:/qdrant/storage docker.io/qdrant/qdrant | Out-Null
    Write-Host "qdrant container created and started"
}
podman ps --filter "name=^qdrant$"
