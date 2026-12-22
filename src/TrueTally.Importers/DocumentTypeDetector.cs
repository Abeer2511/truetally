using TrueTally.Core;

namespace TrueTally.Importers;

public enum UploadInspectionOutcome
{
    Queued,
    Unsupported,
    PasswordProtected,
}

public sealed record UploadInspectionResult(
    UploadInspectionOutcome Outcome,
    string DocType,
    WordDocument? WordDocument);

/// <summary>
/// Inspects uploaded bytes without persisting passwords or storing encrypted files (D-042, D-070).
/// </summary>
public static class DocumentTypeDetector
{
    private static readonly byte[] CfbMagic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
    private static readonly byte[] ZipMagic = [0x50, 0x4B, 0x03, 0x04];

    public static UploadInspectionResult InspectForUpload(string? fileName, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        // Encrypted Excel workbooks (.xlsx) are OLE2/CFB packages starting with D0 CF 11 E0 A1 B1 1A E1 (D-042).
        if (bytes.Length >= CfbMagic.Length && bytes.AsSpan(0, CfbMagic.Length).SequenceEqual(CfbMagic))
        {
            return new UploadInspectionResult(UploadInspectionOutcome.PasswordProtected, DocTypes.Unknown, null);
        }

        if (LooksLikeXlsx(fileName, bytes))
        {
            try
            {
                var docType = DetectXlsxDocType(bytes);
                return new UploadInspectionResult(UploadInspectionOutcome.Queued, docType, null);
            }
            catch (StatementParseException ex) when (ex.Code == "password_protected")
            {
                return new UploadInspectionResult(UploadInspectionOutcome.PasswordProtected, DocTypes.Unknown, null);
            }
            catch (StatementParseException)
            {
                var hasXlsxExt = !string.IsNullOrWhiteSpace(fileName)
                    && fileName.Trim().EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
                return hasXlsxExt
                    ? new UploadInspectionResult(UploadInspectionOutcome.Queued, DocTypes.Unknown, null)
                    : new UploadInspectionResult(UploadInspectionOutcome.Unsupported, DocTypes.Unknown, null);
            }
        }

        var looksLikePdf = LooksLikePdf(fileName, bytes);
        if (!looksLikePdf)
        {
            return new UploadInspectionResult(UploadInspectionOutcome.Unsupported, DocTypes.Unknown, null);
        }

        try
        {
            var wordDocument = PdfWordReader.Read(bytes, allowEmptyPages: true);
            var docType = DetectPdfDocType(wordDocument);
            return new UploadInspectionResult(UploadInspectionOutcome.Queued, docType, wordDocument);
        }
        catch (PdfWordReadException ex) when (ex.Code == "password_protected")
        {
            return new UploadInspectionResult(UploadInspectionOutcome.PasswordProtected, DocTypes.Unknown, null);
        }
        catch (PdfWordReadException)
        {
            // Unencrypted PDF with missing text layer or malformed content is queued so parse_document
            // records the rejection cleanly (schema.md: reject_code = no_text_layer / invalid_pdf).
            return new UploadInspectionResult(UploadInspectionOutcome.Queued, DocTypes.Unknown, null);
        }
    }

    public static string DetectPdfDocType(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var hasSbiBrand = false;
        var hasTransaction = false;
        var hasCredit = false;
        var hasDebit = false;
        var hasBalance = false;
        var hasDate = false;
        var hasRefChqHeader = false;
        var hasAxisBrand = false;
        var hasAxisUrl = false;
        var hasIciciBrand = false;
        var hasParticulars = false;
        var hasTran = false;
        var hasCard = false;
        var hasAmount = false;
        var hasDetails = false;
        var hasSerNo = false;
        var hasCdsl = false;
        var hasConsolidated = false;
        var hasIsin = false;
        var hasDemat = false;
        var hasCasToken = false;
        var hasHoldingToken = false;

        foreach (var page in document.Pages)
        {
            foreach (var word in page.Words)
            {
                var token = word.Text.Trim(',', '.', ':', ';', '(', ')', '[', ']');
                if (token.Equals("SBI", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("sbi.co.in", StringComparison.OrdinalIgnoreCase))
                {
                    hasSbiBrand = true;
                }
                else if (token.Equals("Axis", StringComparison.OrdinalIgnoreCase))
                {
                    hasAxisBrand = true;
                }
                else if (token.Contains("axis.bank.in", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("axisbank", StringComparison.OrdinalIgnoreCase))
                {
                    hasAxisUrl = true;
                }
                else if (token.Equals("ICICI", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("icici.bank.in", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("icicibank", StringComparison.OrdinalIgnoreCase))
                {
                    hasIciciBrand = true;
                }
                else if (token.StartsWith("SerNo", StringComparison.OrdinalIgnoreCase))
                {
                    hasSerNo = true;
                }
                else if (token.Equals("Transaction", StringComparison.OrdinalIgnoreCase))
                {
                    hasTransaction = true;
                }
                else if (token.Equals("Details", StringComparison.OrdinalIgnoreCase))
                {
                    hasDetails = true;
                }
                else if (token.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                {
                    hasAmount = true;
                }
                else if (token.Equals("Card", StringComparison.OrdinalIgnoreCase)
                    || token.Equals("Cardholder", StringComparison.OrdinalIgnoreCase))
                {
                    hasCard = true;
                }
                else if (token.Equals("Credit", StringComparison.OrdinalIgnoreCase))
                {
                    hasCredit = true;
                }
                else if (token.Equals("Debit", StringComparison.OrdinalIgnoreCase))
                {
                    hasDebit = true;
                }
                else if (token.Equals("Balance", StringComparison.OrdinalIgnoreCase))
                {
                    hasBalance = true;
                }
                else if (token.Equals("Date", StringComparison.OrdinalIgnoreCase))
                {
                    hasDate = true;
                }
                else if (token.StartsWith("Ref.No", StringComparison.OrdinalIgnoreCase))
                {
                    hasRefChqHeader = true;
                }
                else if (token.Equals("Particulars", StringComparison.OrdinalIgnoreCase))
                {
                    hasParticulars = true;
                }
                else if (token.Equals("Tran", StringComparison.OrdinalIgnoreCase))
                {
                    hasTran = true;
                }
                else if (token.Equals("CDSL", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("cdslindia", StringComparison.OrdinalIgnoreCase))
                {
                    hasCdsl = true;
                }
                else if (token.Equals("Consolidated", StringComparison.OrdinalIgnoreCase))
                {
                    hasConsolidated = true;
                }
                else if (token.Equals("ISIN", StringComparison.OrdinalIgnoreCase))
                {
                    hasIsin = true;
                }
                else if (token.Equals("Demat", StringComparison.OrdinalIgnoreCase)
                    || token.Equals("Depository", StringComparison.OrdinalIgnoreCase))
                {
                    hasDemat = true;
                }
                else if (token.Equals("CAS", StringComparison.OrdinalIgnoreCase))
                {
                    hasCasToken = true;
                }
                else if (token.Equals("HOLDING", StringComparison.OrdinalIgnoreCase)
                    || token.Equals("HOLDINGS", StringComparison.OrdinalIgnoreCase))
                {
                    hasHoldingToken = true;
                }
            }
        }

        if (hasCdsl
            && ((hasConsolidated && (hasIsin || hasDemat || hasHoldingToken))
                || (hasCasToken && (hasIsin || hasDemat))))
        {
            return DocTypes.CdslCas;
        }

        if (hasIciciBrand
            && hasCard
            && hasCredit
            && hasDate
            && hasTransaction
            && hasDetails
            && hasAmount
            && (hasSerNo || !hasTran))
        {
            return DocTypes.IciciCard;
        }

        if ((hasAxisBrand || hasAxisUrl)
            && hasCard
            && hasCredit
            && hasDate
            && hasTransaction
            && hasDetails
            && hasAmount
            && !(hasTran && hasParticulars))
        {
            return DocTypes.AxisCard;
        }

        if (hasSbiBrand
            && hasCard
            && hasCredit
            && hasDate
            && hasTransaction
            && hasDetails
            && hasAmount
            && !hasRefChqHeader
            && !hasParticulars)
        {
            return DocTypes.SbiCard;
        }

        if (hasParticulars && (hasAxisBrand || hasTran) && hasBalance && hasDebit && hasCredit && !hasRefChqHeader && !hasIciciBrand && !hasSerNo)
        {
            return DocTypes.AxisStatement;
        }

        if (hasRefChqHeader
            || (hasSbiBrand && !hasParticulars && !hasCard && (hasBalance || hasTransaction))
            || (hasDate && hasTransaction && hasCredit && hasDebit && hasBalance && !hasParticulars))
        {
            return DocTypes.SbiStatement;
        }

        return DocTypes.Unknown;
    }

    public static string DetectXlsxDocType(byte[] bytes)
    {
        using var workbook = IndmoneyWorkbookHelpers.OpenWorkbook(bytes);
        if (IndmoneyLrsParser.FindSheetAndHeader(workbook).Sheet is not null)
        {
            return DocTypes.IndmoneyLrs;
        }

        if (IndmoneyWalletParser.FindSheetAndHeader(workbook).Sheet is not null)
        {
            return DocTypes.IndmoneyWallet;
        }

        if (IndmoneyHoldingsParser.FindSheetAndHeader(workbook).Sheet is not null)
        {
            return DocTypes.IndmoneyHoldings;
        }

        return DocTypes.Unknown;
    }

    private static bool LooksLikePdf(string? fileName, byte[] bytes)
    {
        if (bytes.Length >= PdfMagic.Length && bytes.AsSpan(0, PdfMagic.Length).SequenceEqual(PdfMagic))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(fileName)
            && fileName.Trim().EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeXlsx(string? fileName, byte[] bytes)
    {
        if (!string.IsNullOrWhiteSpace(fileName)
            && fileName.Trim().EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return bytes.Length >= ZipMagic.Length
            && bytes.AsSpan(0, ZipMagic.Length).SequenceEqual(ZipMagic)
            && !LooksLikePdf(fileName, bytes);
    }
}
