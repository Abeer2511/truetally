import { ApiError } from "@/api/client";

export function describeHttpStatus(status: number): string {
  switch (status) {
    case 400:
      return "Please check your inputs and try again.";
    case 401:
      return "TrueTally is locked. Enter your passphrase to continue.";
    case 403:
      return "You do not have permission to perform this action.";
    case 404:
      return "The requested item could not be found.";
    case 409:
      return "This action conflicts with the current state. Refresh and try again.";
    case 413:
      return "The uploaded file is larger than the allowed size limit.";
    case 429:
      return "Too many attempts. Please wait a bit before trying again.";
    case 502:
    case 503:
    case 504:
      return "Could not reach the TrueTally service. Check that it is running and try again.";
    default:
      return status >= 500
        ? "Something went wrong inside TrueTally. Please try again."
        : "The request could not be completed. Please try again.";
  }
}

export function toDisplayErrorMessage(error: unknown, fallback: string): string {
  if (error instanceof ApiError) {
    if (error.isLocked) {
      return "TrueTally is locked. Enter your passphrase to continue.";
    }
    return error.message;
  }

  if (error instanceof Error) {
    const msg = error.message.trim();
    if (/^(failed to fetch|networkerror|load failed|network request failed)/i.test(msg)) {
      return "Could not reach TrueTally. Check that the service is running and try again.";
    }
    if (msg.length > 0) {
      return msg;
    }
  }

  return fallback;
}

export function describeDocumentError(
  codeOrCheck: string | null | undefined,
  rejectCode?: string | null,
): string | null {
  const key = codeOrCheck ?? rejectCode;
  if (!key) {
    return null;
  }

  switch (key) {
    case "password_protected":
      return "This PDF is still password-protected. Open it in Chrome or Edge, print using 'Save as PDF' to remove the password, and upload that copy.";
    case "unsupported":
      return "This file format is not supported here. Upload a browser-saved SBI or Axis statement PDF.";
    case "unknown_layout":
      return "TrueTally did not recognize this PDF as a supported SBI or Axis savings statement. Check that it is a browser-saved bank statement PDF.";
    case "no_statement_table":
      return "TrueTally opened the PDF, but could not find a transaction table with the bank's column headers.";
    case "no_text_layer":
      return "This PDF has no selectable text on that page (it may be scanned or saved with 'Microsoft Print to PDF'). Re-save it from Chrome or Edge using 'Save as PDF'.";
    case "invalid_pdf":
      return "This file could not be read as a valid PDF. Download it again from your bank and save an unlocked copy via Chrome or Edge.";
    case "missing_opening_balance":
      return "TrueTally could not find the opening balance on this statement.";
    case "missing_closing_balance":
      return "TrueTally could not find the closing balance on this statement.";
    case "running_balance":
    case "closing_balance":
    case "transaction_total":
    case "balance_check_failed":
      return "A balance or total check on the statement did not add up at the page and row shown below.";
    case "invalid_amount":
    case "invalid_row":
      return "A row in the statement table had an unreadable date or amount at the page and row shown below.";
    case "backup_failed":
      return "Creating the encrypted backup failed. Check disk space and folder permissions on Health.";
    case "document_not_found":
    case "missing_content":
      return "The stored file for this import job could not be found. Try uploading the statement again.";
    default:
      return null;
  }
}
