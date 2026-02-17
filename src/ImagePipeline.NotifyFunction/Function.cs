using System.Text.Json;
using Amazon.Lambda.Core;
using Amazon.Lambda.SQSEvents;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using ImagePipeline.Common.Models;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ImagePipeline.NotifyFunction;

public class Function
{
    private readonly IAmazonSimpleNotificationService _snsClient;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public Function() : this(new AmazonSimpleNotificationServiceClient())
    {
    }

    public Function(IAmazonSimpleNotificationService snsClient)
    {
        _snsClient = snsClient;
    }

    public async Task FunctionHandler(SQSEvent evt, ILambdaContext context)
    {
        string topicArn = Environment.GetEnvironmentVariable("NOTIFICATION_TOPIC_ARN") ?? throw new InvalidOperationException("NOTIFICATION_TOPIC_ARN not set");

        foreach (SQSEvent.SQSMessage msg in evt.Records)
        {
            string? imageId = null;
            string? objectKey = null;
            string? errorDetail = null;

            try
            {
                var s3Event = JsonSerializer.Deserialize<S3EventNotification>(msg.Body, JsonOptions);
                if (s3Event?.Records != null && s3Event.Records.Count > 0)
                {
                    var record = s3Event.Records[0];
                    objectKey = record.S3?.Object?.Key;
                    if (!string.IsNullOrEmpty(objectKey))
                        imageId = objectKey.Split('/')[0];
                }
            }
            catch
            {
                objectKey = msg.Body;
            }

            if (msg.Body.Length > 2000)
                errorDetail = msg.Body[..2000] + "...";
            else
                errorDetail = msg.Body;

            string subject = string.IsNullOrEmpty(imageId)
                ? "Image processing failed (unknown image)"
                : $"Image processing failed: {imageId}";

            string message = $"Image processing failed.\nImageId: {imageId ?? "unknown"}\nKey: {objectKey ?? "unknown"}\nMessageId: {msg.MessageId}\n\nBody (excerpt):\n{errorDetail}";

            await _snsClient.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn,
                Subject = subject,
                Message = message
            });

            context.Logger.LogInformation($"Published failure notification for message {msg.MessageId}");
        }
    }
}
