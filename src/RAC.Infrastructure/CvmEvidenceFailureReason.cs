namespace RAC.Infrastructure;

// Only closed, non-identifying reasons. No row, field value or inner exception.
internal enum CvmEvidenceFailureReason
{
    Unknown=0, HeaderSchema, CsvSyntax, Identity, Duplicate, Date, Status, Limit,
    UnsupportedEncoding, HttpStatus, HttpMetadata, Freshness, Transport, Deadline, Projection,
    DuplicateExact, DuplicateIdentity, DuplicateCode, DuplicateCrossKey, DuplicatePairConflict
}

internal enum CvmCsvSyntaxDetail
{
    MissingColumns, ExcessColumns, NoData, UnexpectedQuote, UnterminatedQuote,
    BareCr, AfterQuote, Tab, AsciiControl, C1Control
}

internal sealed class CvmEvidenceFormatException(CvmEvidenceFailureReason reason,CvmCsvSyntaxDetail? csvSyntaxDetail=null)
    : FormatException("Invalid CVM issuer evidence format.")
{
    internal CvmEvidenceFailureReason Reason {get;}=Enum.IsDefined(reason)?reason:CvmEvidenceFailureReason.Unknown;
    internal CvmCsvSyntaxDetail? CsvSyntaxDetail {get;}=
        reason==CvmEvidenceFailureReason.CsvSyntax&&csvSyntaxDetail is { } detail&&Enum.IsDefined(detail)
            ?detail:null;
}

internal sealed class CvmEvidenceUnavailableException(CvmEvidenceFailureReason reason)
    : InvalidOperationException("CVM issuer evidence unavailable.")
{
    internal CvmEvidenceFailureReason Reason {get;}=Enum.IsDefined(reason)?reason:CvmEvidenceFailureReason.Unknown;
}
