# Serverless Image Pipeline

AWS serverless application that accepts image uploads via a public API, stores originals in S3, processes them into multiple resize/crop variants, and sends email notifications on success or failure.

## Architecture

- **API Gateway** (REST, API Key auth) → **Upload Lambda** → **S3** (source bucket)
- **S3** (object created) → **SQS** (processing queue) → **Process Lambda**
- **Process Lambda** → **S3** (processed bucket), **SNS** (email), **EventBridge** (event)
- **SQS DLQ** → **Notify Lambda** → **SNS** (failure email)

## Prerequisites

- .NET 10 SDK
- AWS SAM CLI
- AWS CLI configured with sufficient permissions

## Build

```bash
# Restore and build the solution
dotnet restore
dotnet build

# Build Lambda artifacts for SAM
sam build
```

## Deploy

1. Set the notification email and optional stack name:

   ```bash
   export NOTIFICATION_EMAIL=your-email@example.com
   ```

2. Deploy:

   ```bash
   sam deploy --parameter-overrides "NotificationEmail=$NOTIFICATION_EMAIL"
   ```

   Or use the guided flow (first time):

   ```bash
   sam deploy --guided
   ```

3. Confirm the SNS email subscription in your inbox.

4. Get the API URL and API Key from stack outputs:

   ```bash
   aws cloudformation describe-stacks --stack-name serverless-image-pipeline --query 'Stacks[0].Outputs'
   ```

   To retrieve the API Key value (after deployment):

   ```bash
   aws apigateway get-api-key --api-key <ApiKeyId> --include-value --query 'value' --output text
   ```

## Test Upload

```bash
curl -X POST "https://<api-id>.execute-api.<region>.amazonaws.com/prod/upload" \
  -H "x-api-key: <your-api-key>" \
  -H "Content-Type: multipart/form-data; boundary=----FormBoundary" \
  -F "file=@/path/to/image.jpg"
```

Allowed types: JPEG, PNG, WebP, GIF. Max size: 10 MB.

## Resize Variants

Each uploaded image is turned into four variants:

| Name      | Size     | Mode   |
|-----------|----------|--------|
| thumbnail | 150×150  | Crop   |
| small     | 300×300  | Max    |
| medium    | 800×600  | Max    |
| large     | 1920×1080| Max    |

Outputs are stored in the processed bucket under `{imageId}/{name}.{ext}`.

## Run Tests

```bash
dotnet test
```

## Project Layout

- `src/ImagePipeline.Common` – DTOs and constants
- `src/ImagePipeline.UploadFunction` – API upload handler
- `src/ImagePipeline.ProcessFunction` – SQS-triggered resize/notify
- `src/ImagePipeline.NotifyFunction` – DLQ failure notifications
- `template.yaml` – SAM template (API Gateway, Lambdas, S3, SQS, SNS)

## License

MIT
