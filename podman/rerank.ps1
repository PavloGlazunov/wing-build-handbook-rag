# Starts (or creates) the local reranker container used by `search --rerank` / `eval-retrieval --rerank`: Hugging Face
# text-embeddings-inference serving a cross-encoder. API: http://localhost:8089/rerank  Model cache: named volume tei_models
# The first start downloads the model (bge-reranker-v2-m3 is about 2.2 GB) and loads it, which takes a minute or two; later starts reuse the volume.
# CPU only. For a GPU use the matching TEI image tag and add --device nvidia.com/gpu=all by hand.
param(
    [string]$Model = "BAAI/bge-reranker-v2-m3",
    [string]$Image = "ghcr.io/huggingface/text-embeddings-inference:cpu-latest",
    [int]$Port = 8089,
    # Longest input in tokens; longer chunks are cut (auto-truncate). 0 = the model's own limit (8192). TEI has no separate
    # input-length flag: --max-batch-tokens caps the input too. A cross-encoder on a CPU is far faster at 512, but an answer
    # in the tail of a long chunk is not seen. Changing it needs a new container: podman rm tei-rerank.
    [int]$MaxTokens = 0
)

podman info *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Error "Podman is not reachable. On Windows start the VM first: podman machine start (first time: podman machine init)."
    exit 1
}

$existing = podman ps -a --filter "name=^tei-rerank$" --format "{{.Names}}"
if ($existing -eq "tei-rerank") {
    podman start tei-rerank | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman start tei-rerank failed."; exit 1 }
    Write-Host "tei-rerank container started"
} else {
    $teiArgs = @("--model-id", $Model)
    if ($MaxTokens -gt 0) { $teiArgs += @("--max-batch-tokens", $MaxTokens) }
    podman run -d --name tei-rerank -p "${Port}:80" -v tei_models:/data $Image @teiArgs | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "podman run failed."; exit 1 }
    Write-Host "tei-rerank container created and started (model download on first start)"
}

# /health answers 200 only once the model is loaded. 127.0.0.1, not localhost: Windows PowerShell 5.1 tries ::1 first.
$ready = $false
for ($i = 0; $i -lt 300 -and -not $ready; $i++) {
    try { Invoke-WebRequest -Uri "http://127.0.0.1:$Port/health" -TimeoutSec 2 -UseBasicParsing | Out-Null; $ready = $true } catch { Start-Sleep -Seconds 1 }
}
if (-not $ready) { Write-Error "The reranker did not answer on http://127.0.0.1:$Port within 5 minutes. Check: podman logs tei-rerank"; exit 1 }
podman ps --filter "name=^tei-rerank$"
