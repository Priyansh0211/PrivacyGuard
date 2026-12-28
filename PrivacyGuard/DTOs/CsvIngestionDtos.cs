using Microsoft.AspNetCore.Http;

namespace PrivacyGuard.DTOs
{
    // Form fields of POST /api/ingestion/csv/preview and /api/ingestion/csv/start (multipart/form-data).
    public class CsvIngestionUploadDto
    {
        public IFormFile? File { get; set; }

        // The system this file was exported from (for example the university ERP). Needed when the file has a
        // key column (enrollment no, student id ...): Kavach remembers each key for that system, so the same
        // person is updated next time instead of being added again.
        public Guid? DataSourceId { get; set; }

        // Branch / campus the people belong to (optional).
        public Guid? OrgUnitId { get; set; }

        // Header of the key column when it is not one Kavach knows (for example "Univ_Reg_Code").
        public string? KeyColumn { get; set; }
    }

    // Which CSV header was used for each Kavach field (null = not found in the file).
    public sealed record CsvColumnMap(
        string? ExternalReferenceId,
        string? FullName,
        string? Email,
        string? PhoneNumber,
        string? ConsumerNo,
        string? DateOfBirth,
        string? Class,
        string? PreferredLocale);

    public sealed record CsvRowProblem(int RowNumber, string Problem);

    // What a file would do, checked without loading anything.
    public sealed record CsvPreviewResponse(
        string FileName,
        int TotalRows,
        int ValidRows,
        int InvalidRows,
        int RowsWithKey,
        int DuplicateKeysInFile,
        bool NeedsDataSource,
        CsvColumnMap Columns,
        List<string> UnusedColumns,
        List<string> Warnings,
        List<CsvRowProblem> Problems);

    // The file was staged; the job loads it in the background. Follow it with GET /api/ingestion/jobs/{jobId}.
    public sealed record CsvIngestionStarted(Guid JobId, int RowsSent, string Note);
}
