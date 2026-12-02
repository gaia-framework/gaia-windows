using Gaia.Sdk.Projects;

namespace GaiaDesktop.Shared.ViewModels;

public static class KnowledgeImportStatus
{
    public static bool CanRetry(ProjectEntry entry) => entry.Status == "failed" &&
        entry.ErrorCode is not ("document_ocr_required" or "document_invalid_pdf" or "document_too_much_text" or "document_too_many_pages" or "document_no_text");

    public static string Describe(ProjectEntry entry) => entry.Status switch
    {
        "ready" => "Ready",
        "uploading" => "Saving original…",
        "queued" => "Waiting to process…",
        "extracting" => "Reading document…",
        "indexing" => "Preparing for search…",
        "deleting" => "Removing…",
        "failed" => entry.ErrorCode switch
        {
            "document_ocr_required" => "This scan needs OCR. Upload a text-based copy or ask your administrator to enable OCR and upload again.",
            "document_no_text" => "No readable text. Upload a text-based copy or use OCR for a scan.",
            "document_invalid_pdf" => "Check that the PDF opens and is not password protected.",
            "document_too_much_text" => "Split the document into smaller files.",
            "document_too_many_pages" => "Split the PDF into files of up to 500 pages.",
            "document_incomplete_extraction" => "Some pages could not be read. Split the PDF or check the processing limits.",
            "processing_interrupted" => "Processing was interrupted. You can retry when ready.",
            _ => "Processing failed. Retry or contact your administrator."
        },
        _ => entry.Status ?? "Unknown"
    };
}
