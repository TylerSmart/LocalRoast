using System.Text.Json.Serialization;

namespace App.Core.Ingestion;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LlmProvider
{
    Ollama = 0,
    OpenAiCompatible = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IngestionChannel
{
    WebUrl = 0,
    RawText = 1,
    Images = 2,
    Pdf = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IngestionJobStatus
{
    Queued = 0,
    Preprocessing = 1,
    Extracting = 2,
    WaitingForLlmHost = 3,
    ReadyForReview = 4,
    Published = 5,
    Failed = 6,
    Discarded = 7,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PdfExtractionMode
{
    DigitalText = 0,
    VisionRaster = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IngestionJobSortBy
{
    CreatedAt = 0,
    ModifiedAt = 1,
    Name = 2,
    Confidence = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IngestionJobSortDirection
{
    Desc = 0,
    Asc = 1,
}
