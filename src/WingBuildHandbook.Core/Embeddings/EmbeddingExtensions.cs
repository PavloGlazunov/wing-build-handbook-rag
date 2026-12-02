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
        var embeddings = await generator.GenerateAsync([text], For(EmbeddingPurpose.Query), ct);
        return embeddings[0].Vector.ToArray();
    }

    public static async Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
        this IEmbeddingGenerator<string, Embedding<float>> generator, IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return [];
        var embeddings = await generator.GenerateAsync(texts, For(EmbeddingPurpose.Document), ct);
        return embeddings.Select(e => e.Vector.ToArray()).ToList();
    }

    /// <summary>The purpose given in the options; <see cref="EmbeddingPurpose.Document"/> when none is.</summary>
    public static EmbeddingPurpose PurposeOf(EmbeddingGenerationOptions? options) =>
        options?.AdditionalProperties?.TryGetValue(PurposeKey, out EmbeddingPurpose purpose) == true ? purpose : EmbeddingPurpose.Document;

    private static EmbeddingGenerationOptions For(EmbeddingPurpose purpose) =>
        new() { AdditionalProperties = new AdditionalPropertiesDictionary { [PurposeKey] = purpose } };
}
