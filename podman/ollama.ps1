# Starts (or creates) the local Ollama container used for local embeddings (Embeddings:Provider = Ollama) and for the local chat model
# (chat --local, eval --local) and pulls the models. Example: .\podman\ollama.ps1 -Model bge-m3,qwen3:8b
# API: http://localhost:11434  Models: named volume ollama_models
# -Gpu adds NVIDIA GPU passthrough (needs the NVIDIA container toolkit / CDI set up in podman); without it embeddings run on the CPU.
param(
    [string[]]$Model = @("bge-m3"),
    [switch]$Gpu
)

podman info *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Error "Podman is not reachable. On Windows start the VM first: podman machine start (first time: podman machine init)."
    exit 1
}

$existing = podman ps -a --filter "name=^ollama$" --format "{{.Names}}"
if ($existing -eq "ollama") {
    podman start ollama | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman start ollama failed."; exit 1 }
    Write-Host "ollama container started"
} else {
    $runArgs = @("run", "-d", "--name", "ollama", "-p", "11434:11434", "-v", "ollama_models:/root/.ollama")
    if ($Gpu) { $runArgs += @("--device", "nvidia.com/gpu=all") }
    $runArgs += "docker.io/ollama/ollama"
    podman @runArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman run failed (with -Gpu: is the NVIDIA CDI device set up?)."; exit 1 }
    Write-Host "ollama container created and started"
}

# The server needs a moment before `ollama pull` can reach it. 127.0.0.1, not localhost: Windows PowerShell 5.1 tries ::1 first
# for localhost and times out there even though IPv4 answers in milliseconds.
$ready = $false
for ($i = 0; $i -lt 30 -and -not $ready; $i++) {
    try { Invoke-RestMethod -Uri "http://127.0.0.1:11434/api/version" -TimeoutSec 2 | Out-Null; $ready = $true } catch { Start-Sleep -Seconds 1 }
}
if (-not $ready) { Write-Error "Ollama did not answer on http://127.0.0.1:11434 within 30 s. Check: podman logs ollama"; exit 1 }

foreach ($m in $Model) {
    podman exec ollama ollama pull $m
    if ($LASTEXITCODE -ne 0) { Write-Error "ollama pull $m failed."; exit 1 }
}
podman ps --filter "name=^ollama$"
