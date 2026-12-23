namespace RAC.Infrastructure;

// Only closed, non-identifying reasons. No row, field value or inner exception.
internal enum CvmEvidenceFailureReason
{
    Unknown=0, HeaderSchema, CsvSyntax, Identity, Duplicate, Date, Status, Limit,
    UnsupportedEncoding, HttpStatus, HttpMetadata, Freshness, Transport, Deadline, Projection,
    DuplicateExact, DuplicateIdentity, DuplicateCode, DuplicateCrossKey, DuplicatePairConflict
}

internal sealed class CvmEvidenceFormatException(CvmEvidenceFailureReason reason)
    : FormatException("Invalid CVM issuer evidence format.")
{
    internal CvmEvidenceFailureReason Reason {get;}=Enum.IsDefined(reason)?reason:CvmEvidenceFailureReason.Unknown;
}

internal sealed class CvmEvidenceUnavailableException(CvmEvidenceFailureReason reason)
    : InvalidOperationException("CVM issuer evidence unavailable.")
{
    internal CvmEvidenceFailureReason Reason {get;}=Enum.IsDefined(reason)?reason:CvmEvidenceFailureReason.Unknown;
}
