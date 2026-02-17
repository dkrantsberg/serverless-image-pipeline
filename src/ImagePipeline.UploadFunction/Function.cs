using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.Core;
using Amazon.S3;
using Amazon.S3.Model;
using ImagePipeline.Common.Constants;
using ImagePipeline.Common.Models;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace ImagePipeline.UploadFunction;

public class Function
{
    private readonly IAmazonS3 _s3Client;
    private const string ApiKeyHeader = "x-api-key";

    public Function() : this(new AmazonS3Client())
    {
    }

    public Function(IAmazonS3 s3Client)
    {
        _s3Client = s3Client;
    }

    public async Task<APIGatewayProxyResponse> FunctionHandler(APIGatewayProxyRequest request, ILambdaContext context)
    {
        if (request.HttpMethod != "POST" || request.Path != "/upload")
        {
            return Respond(400, new UploadResponse("", "error", "Invalid method or path."));
        }

        string? contentType = GetHeader(request, "Content-Type");
        if (string.IsNullOrEmpty(contentType) || !contentType.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return Respond(400, new UploadResponse("", "error", "Content-Type must be multipart/form-data."));
        }

        string? boundary = ExtractBoundary(contentType);
        if (string.IsNullOrEmpty(boundary))
        {
            return Respond(400, new UploadResponse("", "error", "Invalid multipart boundary."));
        }

        byte[] bodyBytes = GetBodyBytes(request);
        if (bodyBytes.Length == 0)
        {
            return Respond(400, new UploadResponse("", "error", "Empty body."));
        }

        if (bodyBytes.Length > ImageSizeDefinitions.MaxUploadBytes)
        {
            return Respond(400, new UploadResponse("", "error", $"File size exceeds {ImageSizeDefinitions.MaxUploadBytes / (1024 * 1024)} MB."));
        }

        if (!TryParseFilePart(bodyBytes, boundary, out byte[]? fileBytes, out string? fileContentType, out string? fileName))
        {
            return Respond(400, new UploadResponse("", "error", "No file part or invalid multipart body."));
        }

        // fileBytes is guaranteed non-null when TryParseFilePart returns true
        if (fileBytes!.Length > ImageSizeDefinitions.MaxUploadBytes)
        {
            return Respond(400, new UploadResponse("", "error", $"File size exceeds {ImageSizeDefinitions.MaxUploadBytes / (1024 * 1024)} MB."));
        }

        if (string.IsNullOrEmpty(fileContentType) || !ImageSizeDefinitions.AllowedContentTypes.Contains(fileContentType.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return Respond(400, new UploadResponse("", "error", "Invalid or disallowed image content type. Allowed: JPEG, PNG, WebP, GIF."));
        }

        string imageId = Guid.NewGuid().ToString("N");
        string safeFileName = string.IsNullOrEmpty(fileName) ? "image" : Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(Path.GetExtension(safeFileName)))
        {
            safeFileName += GetExtensionForContentType(fileContentType);
        }
        string objectKey = $"{imageId}/{safeFileName}";

        string bucketName = Environment.GetEnvironmentVariable("SOURCE_BUCKET_NAME") ?? throw new InvalidOperationException("SOURCE_BUCKET_NAME not set");

        var putRequest = new PutObjectRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            InputStream = new MemoryStream(fileBytes),
            ContentType = fileContentType,
        };
        putRequest.Metadata.Add("original-filename", safeFileName);
        putRequest.Metadata.Add("image-id", imageId);

        await _s3Client.PutObjectAsync(putRequest);

        return Respond(200, new UploadResponse(imageId, "accepted", $"Uploaded. Key: {objectKey}"));
    }

    private static byte[] GetBodyBytes(APIGatewayProxyRequest request)
    {
        if (string.IsNullOrEmpty(request.Body))
            return [];

        if (request.IsBase64Encoded)
            return Convert.FromBase64String(request.Body);

        return Encoding.UTF8.GetBytes(request.Body);
    }

    private static string? ExtractBoundary(string contentType)
    {
        var match = Regex.Match(contentType, @"boundary\s*=\s*[""]?([^"";\s]+)[""]?", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    private static bool TryParseFilePart(byte[] body, string boundary, out byte[]? fileBytes, out string? fileContentType, out string? fileName)
    {
        fileBytes = null;
        fileContentType = null;
        fileName = null;

        byte[] firstBoundaryBytes = Encoding.UTF8.GetBytes("--" + boundary.Trim());
        byte[] boundaryBytes = Encoding.UTF8.GetBytes("\r\n--" + boundary.Trim());
        
        int idx = 0;
        int partStart = 0;
        
        // Check if the body starts with the first boundary
        if (body.Length >= firstBoundaryBytes.Length)
        {
            bool startsWithBoundary = true;
            for (int i = 0; i < firstBoundaryBytes.Length; i++)
            {
                if (body[i] != firstBoundaryBytes[i])
                {
                    startsWithBoundary = false;
                    break;
                }
            }
            
            if (startsWithBoundary)
            {
                idx = 0;
                partStart = firstBoundaryBytes.Length;
                // Skip \r\n after boundary if present
                if (partStart + 1 < body.Length && body[partStart] == '\r' && body[partStart + 1] == '\n')
                {
                    partStart += 2;
                }
            }
            else
            {
                // Look for subsequent boundaries with \r\n prefix
                idx = FindSequence(body, boundaryBytes, 0);
                if (idx < 0)
                    return false;
                partStart = idx + boundaryBytes.Length;
                // Skip \r\n after boundary if present
                if (partStart + 1 < body.Length && body[partStart] == '\r' && body[partStart + 1] == '\n')
                {
                    partStart += 2;
                }
            }
        }
        else
        {
            return false;
        }
        
        while (true)
        {
            if (partStart < 0)
                break;
            if (partStart >= body.Length)
                break;

            if (partStart + 2 <= body.Length && body[partStart] == '-' && body[partStart + 1] == '-')
                break;

            int nextBoundary = FindSequence(body, boundaryBytes, partStart);
            int partEnd = nextBoundary < 0 ? body.Length : nextBoundary;
            int headerEnd = FindSequence(body, [ (byte)'\r', (byte)'\n', (byte)'\r', (byte)'\n' ], partStart);
            if (headerEnd < 0 || headerEnd >= partEnd)
            {
                // No more parts to parse
                break;
            }

            string headers = Encoding.UTF8.GetString(body, partStart, headerEnd - partStart);
            int bodyStart = headerEnd + 4;
            if (bodyStart < partEnd)
            {
                var contentDisposition = Regex.Match(headers, @"filename\s*=\s*[""']?([^""'\r\n;]+)[""']?", RegexOptions.IgnoreCase);
                var contentTypeMatch = Regex.Match(headers, @"Content-Type:\s*([^\r\n]+)", RegexOptions.IgnoreCase);
                if (contentDisposition.Success && (contentDisposition.Groups[1].Success && !string.IsNullOrWhiteSpace(contentDisposition.Groups[1].Value)))
                {
                    fileName = contentDisposition.Groups[1].Value.Trim();
                    fileContentType = contentTypeMatch.Success ? contentTypeMatch.Groups[1].Value.Trim() : "application/octet-stream";
                    int len = partEnd - bodyStart;
                    fileBytes = new byte[len];
                    Buffer.BlockCopy(body, bodyStart, fileBytes, 0, len);
                    return true;
                }
            }

            // Look for next part (if any)
            break;
        }

        return false;
    }

    private static int FindSequence(byte[] source, byte[] pattern, int startIndex)
    {
        for (int i = startIndex; i <= source.Length - pattern.Length; i++)
        {
            bool found = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (source[i + j] != pattern[j]) { found = false; break; }
            }
            if (found) return i;
        }
        return -1;
    }

    private static string GetExtensionForContentType(string contentType)
    {
        return contentType.Trim().ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            _ => ".bin"
        };
    }

    private static string? GetHeader(APIGatewayProxyRequest request, string name)
    {
        if (request.Headers == null) return null;
        foreach (var h in request.Headers)
            if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
                return h.Value;
        return null;
    }

    private static APIGatewayProxyResponse Respond(int statusCode, UploadResponse body)
    {
        return new APIGatewayProxyResponse
        {
            StatusCode = statusCode,
            Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
            Body = System.Text.Json.JsonSerializer.Serialize(body)
        };
    }
}
