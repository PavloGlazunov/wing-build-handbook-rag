using System.Diagnostics;
using Microsoft.Extensions.AI;

namespace WingBuildHandbook.Core.Embeddings;

/// <summary>What a text is embedded for; retrieval models embed queries and documents differently.</summary>
public enum EmbeddingPurpose { Document, Query }

public static class EmbeddingExtensions
{
    /// <summary>Key in <see cref="EmbeddingGenerationOptions.AdditionalProperties"/> holding an <see cref="EmbeddingPurpose"/>; each generator maps it to its own setting.</summary>
    public const string PurposeKey = "fpv.purpose";

    public static async Task<float[]> EmbedQueryAsync(
        this IEmbeddingGenerator<string, Embedding<float>> generator, string text, CancellationToken ct)
    {
        var embeddings = await GenerateAsync(generator, [text], EmbeddingPurpose.Query, ct);
        return embeddings[0].Vector.ToArray();
    }

    public static async Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
        this IEmbeddingGenerator<string, Embedding<float>> generator, IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return [];
        var embeddings = await GenerateAsync(generator, texts, EmbeddingPurpose.Document, ct);
        return embeddings.Select(e => e.Vector.ToArray()).ToList();
    }

    /// <summary>One <c>embeddings</c> span and duration measurement per call; provider and model come from the generator's <see cref="EmbeddingGeneratorMetadata"/>.</summary>
    private static async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEmbeddingGenerator<string, Embedding<float>> generator, IReadOnlyList<string> texts, EmbeddingPurpose purpose, CancellationToken ct)
    {
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();
        var provider = metadata?.ProviderName ?? "unknown";
        var model = metadata?.DefaultModelId ?? "unknown";
        using var span = Telemetry.StartEmbeddings(provider, model, texts.Count);
        var started = Stopwatch.GetTimestamp();
        Exception? failure = null;
        try
        {
            return await generator.GenerateAsync(texts, For(purpose), ct);
        }
        catch (Exception e)
        {
            failure = e; // the metric tags a cancelled call too, so it never counts as a success
            if (e is not OperationCanceledException || !ct.IsCancellationRequested) span.Fail(e);
            throw;
        }
        finally
        {
            Telemetry.RecordOperation("embeddings", provider, model, Stopwatch.GetElapsedTime(started), failure);
        }
    }

    /// <summary>The purpose given in the options; <see cref="EmbeddingPurpose.Document"/> when none is.</summary>
    public static EmbeddingPurpose PurposeOf(EmbeddingGenerationOptions? options) =>
        options?.AdditionalProperties?.TryGetValue(PurposeKey, out EmbeddingPurpose purpose) == true ? purpose : EmbeddingPurpose.Document;

    private static EmbeddingGenerationOptions For(EmbeddingPurpose purpose) =>
        new() { AdditionalProperties = new AdditionalPropertiesDictionary { [PurposeKey] = purpose } };
}
