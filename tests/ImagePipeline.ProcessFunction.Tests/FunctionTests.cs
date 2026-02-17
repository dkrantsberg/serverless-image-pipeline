using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.Lambda.SQSEvents;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using ImagePipeline.ProcessFunction;
using Moq;

namespace ImagePipeline.ProcessFunction.Tests;

public class FunctionTests
{
    private const string SourceBucket = "source-bucket";
    private const string ProcessedBucket = "processed-bucket";
    private const string TopicArn = "arn:aws:sns:us-east-1:123456789012:topic";

    [Fact]
    public async Task FunctionHandler_ParsesS3EventFromSqsBody()
    {
        var sqsBody = """
            {"Records":[{"eventVersion":"2.1","eventSource":"aws:s3","s3":{"bucket":{"name":"my-bucket"},"object":{"key":"img123/photo.jpg","size":1000}}}]}
            """;
        var sqsEvent = new SQSEvent
        {
            Records = new List<SQSEvent.SQSMessage>
            {
                new() { Body = sqsBody }
            }
        };

        var mockS3 = new Mock<IAmazonS3>();
        mockS3
            .Setup(x => x.GetObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Would need real image stream"));

        var mockSns = new Mock<IAmazonSimpleNotificationService>();
        var mockEventBridge = new Mock<IAmazonEventBridge>();

        Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", SourceBucket);
        Environment.SetEnvironmentVariable("PROCESSED_BUCKET_NAME", ProcessedBucket);
        Environment.SetEnvironmentVariable("NOTIFICATION_TOPIC_ARN", TopicArn);
        Environment.SetEnvironmentVariable("EVENT_BUS_NAME", "default");

        try
        {
            var function = new Function(mockS3.Object, mockSns.Object, mockEventBridge.Object);

            await Assert.ThrowsAsync<InvalidOperationException>(() => function.FunctionHandler(sqsEvent, null!));

            mockS3.Verify(
                x => x.GetObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", null);
            Environment.SetEnvironmentVariable("PROCESSED_BUCKET_NAME", null);
            Environment.SetEnvironmentVariable("NOTIFICATION_TOPIC_ARN", null);
            Environment.SetEnvironmentVariable("EVENT_BUS_NAME", null);
        }
    }

    [Fact]
    public async Task FunctionHandler_WhenS3EventHasNoRecords_DoesNotCallS3()
    {
        var sqsBody = """{"Records":[]}""";
        var sqsEvent = new SQSEvent
        {
            Records = new List<SQSEvent.SQSMessage>
            {
                new() { Body = sqsBody }
            }
        };

        var mockS3 = new Mock<IAmazonS3>();
        var mockSns = new Mock<IAmazonSimpleNotificationService>();
        var mockEventBridge = new Mock<IAmazonEventBridge>();

        Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", SourceBucket);
        Environment.SetEnvironmentVariable("PROCESSED_BUCKET_NAME", ProcessedBucket);
        Environment.SetEnvironmentVariable("NOTIFICATION_TOPIC_ARN", TopicArn);
        Environment.SetEnvironmentVariable("EVENT_BUS_NAME", "default");

        try
        {
            var function = new Function(mockS3.Object, mockSns.Object, mockEventBridge.Object);

            await function.FunctionHandler(sqsEvent, null!);

            mockS3.Verify(
                x => x.GetObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", null);
            Environment.SetEnvironmentVariable("PROCESSED_BUCKET_NAME", null);
            Environment.SetEnvironmentVariable("NOTIFICATION_TOPIC_ARN", null);
            Environment.SetEnvironmentVariable("EVENT_BUS_NAME", null);
        }
    }
}
