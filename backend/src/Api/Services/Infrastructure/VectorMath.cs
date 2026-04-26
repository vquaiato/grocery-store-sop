namespace Api.Services.Infrastructure;

internal static class VectorMath
{
    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || b.Length == 0 || a.Length != b.Length)
            return 0.0;

        double dot = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (var i = 0; i < a.Length; i++)
        {
            var av = a[i];
            var bv = b[i];
            dot += av * bv;
            normA += av * av;
            normB += bv * bv;
        }

        // Epsilon guard for near-zero vectors.
        const double eps = 1e-12;
        if (normA < eps || normB < eps)
            return 0.0;

        var similarity = dot / (Math.Sqrt(normA) * Math.Sqrt(normB));

        // Clamp to [-1, 1] to handle floating-point drift.
        return Math.Clamp(similarity, -1.0, 1.0);
    }
}
