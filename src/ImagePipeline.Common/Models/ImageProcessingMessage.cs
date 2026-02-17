namespace ImagePipeline.Common.Models;

/// <summary>
/// Message serialized into SQS when an image is uploaded to the source bucket.
/// </summary>
public record ImageProcessingMessage(
    string ImageId,
    string BucketName,
    string ObjectKey,
    string ContentType,
    DateTime UploadedAt);
