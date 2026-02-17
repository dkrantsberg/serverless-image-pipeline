namespace ImagePipeline.Common.Models;

/// <summary>
/// Returned by the Upload API after a successful upload.
/// </summary>
public record UploadResponse(
    string ImageId,
    string Status,
    string Message);
