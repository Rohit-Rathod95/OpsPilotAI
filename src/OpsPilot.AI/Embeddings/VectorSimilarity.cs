namespace OpsPilot.AI.Embeddings;

public static class VectorSimilarity
{
    /// <summary>
    /// Computes cosine similarity. Cosine distance is commonly defined as
    /// one minus this value, so higher similarity means lower distance.
    /// </summary>
    public static double CosineSimilarity(
        ReadOnlySpan<float> left,
        ReadOnlySpan<float> right)
    {
        if (left.Length == 0 || right.Length == 0)
        {
            throw new ArgumentException(
                "Vectors cannot be empty.");
        }

        if (left.Length != right.Length)
        {
            throw new ArgumentException(
                "Vectors must have matching dimensions.");
        }

        double dotProduct = 0;
        double leftMagnitudeSquared = 0;
        double rightMagnitudeSquared = 0;

        for (var index = 0; index < left.Length; index++)
        {
            var leftValue = left[index];
            var rightValue = right[index];
            if (!float.IsFinite(leftValue) || !float.IsFinite(rightValue))
            {
                throw new ArgumentException(
                    "Vectors must contain only finite values.");
            }

            dotProduct += (double)leftValue * rightValue;
            leftMagnitudeSquared += (double)leftValue * leftValue;
            rightMagnitudeSquared += (double)rightValue * rightValue;
        }

        if (leftMagnitudeSquared == 0 || rightMagnitudeSquared == 0)
        {
            throw new ArgumentException(
                "Vectors cannot have zero magnitude.");
        }

        var similarity = dotProduct /
            (Math.Sqrt(leftMagnitudeSquared) * Math.Sqrt(rightMagnitudeSquared));
        return Math.Clamp(similarity, -1d, 1d);
    }
}
