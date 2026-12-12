namespace Gaia.Sdk.Contracts.Models.Image
{
    public class ImageGenerationRequest
    {
        public string Model { get; set; } = string.Empty;
        public string? Operation { get; set; }
        public string? SourceMediaId { get; set; }
        public string Prompt { get; set; } = string.Empty;
        public int? Count { get; set; }
        public string? Size { get; set; }
        public string? Quality { get; set; }
        public string? Background { get; set; }
        public string? OutputFormat { get; set; }
        public int? OutputCompression { get; set; }

        public Dictionary<string, object> ToWireBody()
        {
            var body = new Dictionary<string, object> { ["prompt"] = Prompt };
            if (!string.IsNullOrWhiteSpace(Model)) body["model"] = Model;
            if (Operation != null) body["operation"] = Operation;
            if (SourceMediaId != null) body["sourceMediaId"] = SourceMediaId;
            if (Count.HasValue) body["count"] = Count.Value;
            if (Size != null) body["size"] = Size;
            if (Quality != null) body["quality"] = Quality;
            if (Background != null) body["background"] = Background;
            if (OutputFormat != null) body["outputFormat"] = OutputFormat;
            if (OutputCompression.HasValue) body["outputCompression"] = OutputCompression.Value;
            return body;
        }
    }
}
