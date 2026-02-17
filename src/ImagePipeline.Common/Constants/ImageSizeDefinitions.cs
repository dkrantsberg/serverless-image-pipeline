namespace ImagePipeline.Common.Constants;

/// <summary>
/// Standard image resize/crop definitions.
/// </summary>
public static class ImageSizeDefinitions
{
    public const int MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

    public static readonly string[] AllowedContentTypes =
    [
        "image/jpeg",
        "image/png",
        "image/webp",
        "image/gif"
    ];

    public static readonly IReadOnlyList<ImageSizeDefinition> Sizes =
    [
        new ImageSizeDefinition("thumbnail", 150, 150, ResizeMode.Crop),
        new ImageSizeDefinition("small", 300, 300, ResizeMode.Max),
        new ImageSizeDefinition("medium", 800, 600, ResizeMode.Max),
        new ImageSizeDefinition("large", 1920, 1080, ResizeMode.Max)
    ];
}

public enum ResizeMode
{
    /// <summary>Center crop to exact dimensions.</summary>
    Crop,

    /// <summary>Resize to fit within dimensions, preserve aspect ratio.</summary>
    Max
}

public record ImageSizeDefinition(string Name, int Width, int Height, ResizeMode Mode);
