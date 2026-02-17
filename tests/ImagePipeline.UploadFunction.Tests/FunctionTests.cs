using Amazon.Lambda.APIGatewayEvents;
using Amazon.S3;
using Amazon.S3.Model;
using ImagePipeline.UploadFunction;
using Moq;
using System.Text;

namespace ImagePipeline.UploadFunction.Tests;

public class FunctionTests
{
    private const string SourceBucketName = "test-source-bucket";

    [Fact]
    public async Task FunctionHandler_WhenNotPost_Returns400()
    {
        Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", SourceBucketName);
        try
        {
            var function = new Function(Mock.Of<IAmazonS3>());
            var request = new APIGatewayProxyRequest
            {
                HttpMethod = "GET",
                Path = "/upload",
                Headers = new Dictionary<string, string>()
            };

            var response = await function.FunctionHandler(request, null!);

            Assert.Equal(400, response.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", null);
        }
    }

    [Fact]
    public async Task FunctionHandler_WhenContentTypeNotMultipart_Returns400()
    {
        Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", SourceBucketName);
        try
        {
            var function = new Function(Mock.Of<IAmazonS3>());
            var request = new APIGatewayProxyRequest
            {
                HttpMethod = "POST",
                Path = "/upload",
                Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
                Body = "{}"
            };

            var response = await function.FunctionHandler(request, null!);

            Assert.Equal(400, response.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", null);
        }
    }

    [Fact]
    public async Task FunctionHandler_WhenValidMultipart_CallsS3PutObjectAndReturns200()
    {
        Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", SourceBucketName);
        var mockS3 = new Mock<IAmazonS3>();
        mockS3
            .Setup(x => x.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PutObjectResponse());

        var boundary = "----TestBoundary";
        var body = BuildMultipartBody(boundary, "image/jpeg", "test.jpg", new byte[] { 0xFF, 0xD8, 0xFF });

        try
        {
            var function = new Function(mockS3.Object);
            var request = new APIGatewayProxyRequest
            {
                HttpMethod = "POST",
                Path = "/upload",
                Headers = new Dictionary<string, string> { ["Content-Type"] = $"multipart/form-data; boundary={boundary}" },
                Body = Convert.ToBase64String(body),
                IsBase64Encoded = true
            };

            var response = await function.FunctionHandler(request, null!);

            Assert.Equal(200, response.StatusCode);
            mockS3.Verify(
                x => x.PutObjectAsync(It.Is<PutObjectRequest>(r =>
                    r.BucketName == SourceBucketName &&
                    r.Key.Length > 0 &&
                    r.Key.Contains("/") &&
                    r.ContentType == "image/jpeg"),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SOURCE_BUCKET_NAME", null);
        }
    }

    private static byte[] BuildMultipartBody(string boundary, string contentType, string fileName, byte[] fileContent)
    {
        var sb = new StringBuilder();
        sb.Append($"--{boundary}\r\n");
        sb.Append($"Content-Disposition: form-data; name=\"file\"; filename=\"{fileName}\"\r\n");
        sb.Append($"Content-Type: {contentType}\r\n\r\n");
        var headerBytes = Encoding.UTF8.GetBytes(sb.ToString());
        var endBytes = Encoding.UTF8.GetBytes($"\r\n--{boundary}--\r\n");
        var result = new byte[headerBytes.Length + fileContent.Length + endBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, result, 0, headerBytes.Length);
        Buffer.BlockCopy(fileContent, 0, result, headerBytes.Length, fileContent.Length);
        Buffer.BlockCopy(endBytes, 0, result, headerBytes.Length + fileContent.Length, endBytes.Length);
        return result;
    }
}
