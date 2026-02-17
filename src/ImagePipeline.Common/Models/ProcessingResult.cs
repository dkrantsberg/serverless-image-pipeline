namespace ImagePipeline.Common.Models;

/// <summary>
/// Published to SNS when image processing completes successfully.
/// </summary>
public record ProcessingResult(
    string ImageId,
    string OriginalKey,
    IReadOnlyList<VariantResult> Variants,
    DateTime ProcessedAt);

/// <summary>
/// A single resized/cropped variant.
/// </summary>
public record VariantResult(
    string Name,
    string Key,
    string? PresignedUrl);
