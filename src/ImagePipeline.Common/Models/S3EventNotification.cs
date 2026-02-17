using System.Text.Json.Serialization;

namespace ImagePipeline.Common.Models;

/// <summary>
/// S3 event notification payload (sent to SQS when S3 event notification is configured).
/// </summary>
public record S3EventNotification(
    [property: JsonPropertyName("Records")] IReadOnlyList<S3EventRecord>? Records);

public record S3EventRecord(
    [property: JsonPropertyName("s3")] S3EventEntity? S3);

public record S3EventEntity(
    [property: JsonPropertyName("bucket")] S3BucketEntity? Bucket,
    [property: JsonPropertyName("object")] S3ObjectEntity? Object);

public record S3BucketEntity(
    [property: JsonPropertyName("name")] string? Name);

public record S3ObjectEntity(
    [property: JsonPropertyName("key")] string? Key,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("eTag")] string? ETag,
    [property: JsonPropertyName("contentType")] string? ContentType);
