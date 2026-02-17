using System.Net;
using System.Text.Json;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.Lambda.Core;
using Amazon.Lambda.SQSEvents;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using ImagePipeline.Common.Constants;
using ImagePipeline.Common.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using ResizeModeSharp = SixLabors.ImageSharp.Processing.ResizeMode;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ImagePipeline.ProcessFunction;

public class Function
{
    private readonly IAmazonS3 _s3Client;
    private readonly IAmazonSimpleNotificationService _snsClient;
    private readonly IAmazonEventBridge _eventBridgeClient;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public Function()
        : this(new AmazonS3Client(), new AmazonSimpleNotificationServiceClient(), new AmazonEventBridgeClient())
    {
    }

    public Function(
        IAmazonS3 s3Client,
        IAmazonSimpleNotificationService snsClient,
        IAmazonEventBridge eventBridgeClient)
    {
        _s3Client = s3Client;
        _snsClient = snsClient;
        _eventBridgeClient = eventBridgeClient;
    }

    public async Task FunctionHandler(SQSEvent evt, ILambdaContext context)
    {
        string sourceBucket = Environment.GetEnvironmentVariable("SOURCE_BUCKET_NAME") ?? throw new InvalidOperationException("SOURCE_BUCKET_NAME not set");
        string processedBucket = Environment.GetEnvironmentVariable("PROCESSED_BUCKET_NAME") ?? throw new InvalidOperationException("PROCESSED_BUCKET_NAME not set");
        string topicArn = Environment.GetEnvironmentVariable("NOTIFICATION_TOPIC_ARN") ?? throw new InvalidOperationException("NOTIFICATION_TOPIC_ARN not set");
        string eventBusName = Environment.GetEnvironmentVariable("EVENT_BUS_NAME") ?? "default";

        foreach (SQSEvent.SQSMessage msg in evt.Records)
        {
            try
            {
                var s3Event = JsonSerializer.Deserialize<S3EventNotification>(msg.Body, JsonOptions);
                if (s3Event?.Records == null || s3Event.Records.Count == 0)
                {
                    context?.Logger?.LogWarning("SQS message body is not a valid S3 event");
                    continue;
                }

                foreach (var record in s3Event.Records)
                {
                    string? bucketName = record.S3?.Bucket?.Name;
                    string? objectKey = record.S3?.Object?.Key;
                    if (string.IsNullOrEmpty(bucketName) || string.IsNullOrEmpty(objectKey))
                        continue;

                    objectKey = WebUtility.UrlDecode(objectKey);
                    string imageId = objectKey.Split('/')[0];
                    string extension = Path.GetExtension(objectKey);
                    if (string.IsNullOrEmpty(extension)) extension = ".jpg";

                    using var getResponse = await _s3Client.GetObjectAsync(bucketName, objectKey);
                    await using var sourceStream = getResponse.ResponseStream;
                    
                    // Copy to MemoryStream since S3 stream isn't seekable and ImageSharp needs to seek
                    var memoryStream = new MemoryStream();
                    await sourceStream.CopyToAsync(memoryStream);
                    memoryStream.Position = 0;
                    
                    using var image = await Image.LoadAsync(memoryStream);

                    var variants = new List<VariantResult>();

                    foreach (var sizeDef in ImageSizeDefinitions.Sizes)
                    {
                        using var variantImage = image.Clone(c =>
                        {
                            if (sizeDef.Mode == ImagePipeline.Common.Constants.ResizeMode.Crop)
                                c.Resize(new ResizeOptions { Size = new SixLabors.ImageSharp.Size(sizeDef.Width, sizeDef.Height), Mode = ResizeModeSharp.Crop });
                            else
                                c.Resize(new ResizeOptions { Size = new SixLabors.ImageSharp.Size(sizeDef.Width, sizeDef.Height), Mode = ResizeModeSharp.Max });
                        });

                        string variantKey = $"{imageId}/{sizeDef.Name}{extension}";
                        var ms = new MemoryStream();
                        string contentType = getResponse.Headers.ContentType ?? "image/jpeg";
                        await SaveImageToStreamAsync(variantImage, ms, extension, contentType);
                        ms.Position = 0;

                        await _s3Client.PutObjectAsync(new PutObjectRequest
                        {
                            BucketName = processedBucket,
                            Key = variantKey,
                            InputStream = ms,
                            ContentType = contentType
                        });

                        string publicUrl = $"https://{processedBucket}.s3.amazonaws.com/{Uri.EscapeDataString(variantKey)}";
                        variants.Add(new VariantResult(sizeDef.Name, variantKey, publicUrl));
                    }

                    var result = new ProcessingResult(imageId, objectKey, variants, DateTime.UtcNow);
                    await _snsClient.PublishAsync(new PublishRequest
                    {
                        TopicArn = topicArn,
                        Message = JsonSerializer.Serialize(result),
                        Subject = $"Image processed: {imageId}"
                    });

                    await _eventBridgeClient.PutEventsAsync(new PutEventsRequest
                    {
                        Entries =
                        [
                            new PutEventsRequestEntry
                            {
                                Source = "image-pipeline",
                                DetailType = "ImageProcessed",
                                Detail = JsonSerializer.Serialize(new { imageId, objectKey, processedAt = DateTime.UtcNow }),
                                EventBusName = eventBusName
                            }
                        ]
                    });
                }
            }
            catch (Exception ex)
            {
                context?.Logger?.LogError($"Processing failed: {ex.Message}");
                throw;
            }
        }
    }

    private static async Task SaveImageToStreamAsync(Image image, Stream stream, string extension, string contentType)
    {
        string ext = extension.ToLowerInvariant();
        if (ext is ".png" || contentType.Contains("png", StringComparison.OrdinalIgnoreCase))
            await image.SaveAsPngAsync(stream);
        else if (ext is ".webp" || contentType.Contains("webp", StringComparison.OrdinalIgnoreCase))
            await image.SaveAsWebpAsync(stream);
        else if (ext is ".gif" || contentType.Contains("gif", StringComparison.OrdinalIgnoreCase))
            await image.SaveAsGifAsync(stream);
        else
            await image.SaveAsJpegAsync(stream);
    }

}
