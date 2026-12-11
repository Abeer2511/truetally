using TrueTally.Core;

namespace TrueTally.Api.Http;

internal static class ApiMessages
{
    public const string InvalidRequestFormat = "The request could not be understood. Please check your inputs and try again.";

    public static IResult ValidationProblem(string detail) =>
        TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", detail);

    public static IResult NotFoundProblem(string detail) =>
        TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Not found", detail);

    public static string FormatEntryKind(string? entryKind) => entryKind switch
    {
        EntryKinds.Spend => "Spend",
        EntryKinds.Income => "Income",
        EntryKinds.Refund => "Refund",
        EntryKinds.Transfer => "Transfer",
        EntryKinds.CardPayment => "Card payment",
        EntryKinds.Investment => "Investment",
        EntryKinds.Unclassified => "Unclassified",
        EntryKinds.OpeningBalance => "Opening balance",
        EntryKinds.Adjustment => "Adjustment",
        _ => "Selected",
    };

    public static string DescribeDirectionCategoryMismatch(string entryKind, string direction, string categoryKind)
    {
        if (entryKind == EntryKinds.Spend && direction == LineDirections.Credit)
        {
            return "Money coming in (credit) cannot be labelled as Spend. Choose Income, Refund, Transfer, or Investment instead.";
        }

        if (entryKind == EntryKinds.Income && direction == LineDirections.Debit)
        {
            return "Money going out (debit) cannot be labelled as Income. Choose Spend, Transfer, Card payment, or Investment instead.";
        }

        if (entryKind == EntryKinds.Refund && direction == LineDirections.Debit)
        {
            return "Money going out (debit) cannot be labelled as a Refund. Choose Spend, Transfer, Card payment, or Investment instead.";
        }

        return entryKind switch
        {
            EntryKinds.Spend when categoryKind is not (CategoryKinds.Expense or CategoryKinds.Tax) =>
                "Spend labels require an expense or tax category.",
            EntryKinds.Income when categoryKind != CategoryKinds.Income =>
                "Income labels require an income category.",
            EntryKinds.Refund when categoryKind != CategoryKinds.Expense =>
                "Refund labels require an expense category.",
            _ => "Selected entry kind and category do not match whether money came in or went out.",
        };
    }

    public static string DescribeCategoryForDirectionMismatch(string direction, string categoryKind) =>
        (direction, categoryKind) switch
        {
            (LineDirections.Debit, CategoryKinds.Income) =>
                "Money going out (debit) cannot use an income category. Choose an expense or tax category, or mark it as a Transfer.",
            (LineDirections.Credit, CategoryKinds.Tax) =>
                "Money coming in (credit) cannot use a tax category. Choose an income category, an expense category (for a refund), or mark it as a Transfer.",
            _ => "That category cannot be used with this transaction direction (money in vs. money out).",
        };

    public static string DescribeDefaultCategoryMismatch(string defaultEntryKind, string categoryKind) =>
        defaultEntryKind switch
        {
            EntryKinds.Spend when categoryKind is not (CategoryKinds.Expense or CategoryKinds.Tax) =>
                "Spend rules need an expense or tax default category.",
            EntryKinds.Income when categoryKind != CategoryKinds.Income =>
                "Income rules need an income default category.",
            EntryKinds.Refund when categoryKind != CategoryKinds.Expense =>
                "Refund rules need an expense default category.",
            EntryKinds.Transfer or EntryKinds.CardPayment or EntryKinds.Investment =>
                $"{FormatEntryKind(defaultEntryKind)} rules do not use a default category. Leave Default category empty.",
            _ => "Selected default category does not match the chosen entry kind.",
        };

    public static string DescribeManualEntryBuilderError(string rawMessage) => rawMessage switch
    {
        "An entry must contain at least two postings." =>
            "A manual entry needs at least 2 posting rows.",
        "Entry postings must sum to zero." =>
            "All posting amounts must add up to 0.00.",
        "Spend entries require account and category postings." =>
            "A Spend entry needs at least one account row and one expense or tax category row.",
        "Spend entries require at least one money-out account posting." =>
            "A Spend entry needs at least one negative (money-out) account posting.",
        "Spend entries may only post positive amounts to money_lent accounts." =>
            "In a Spend entry, only Money lent accounts can receive a positive amount.",
        "Spend category postings must be positive expense or tax postings." =>
            "In a Spend entry, expense or tax category amounts must be positive.",
        "Income entries require account postings." =>
            "An Income entry needs at least one account posting.",
        "Income entries require income category postings or a Salary clearing counter-posting." =>
            "An Income entry needs an income category row (or a Salary clearing counter-posting).",
        "Income account postings must be positive." =>
            "In an Income entry, account amounts must be positive (money coming in).",
        "Income category postings must be negative income postings." =>
            "In an Income entry, income category rows must have negative amounts so the entry balances to 0.00.",
        "Refund entries require account and category postings." =>
            "A Refund entry needs at least one account row and one expense category row.",
        "Refund account postings must be positive (money in)." =>
            "In a Refund entry, account amounts must be positive (money coming in).",
        "Refund category postings must be negative expense postings." =>
            "In a Refund entry, expense category rows must have negative amounts so the entry balances to 0.00.",
        "Opening balance entries require one account posting and the Opening balance equity category." =>
            "An Opening balance entry needs one account row and the Opening balance category.",
        "Unclassified entries require one account posting and the Unclassified suspense category." =>
            "An Unclassified entry needs one account row and the Unclassified category.",
        "'transfer' entries require at least two account postings." =>
            "A Transfer entry needs at least two account rows.",
        "'transfer' entries only allow negative income category postings." =>
            "A Transfer entry can only include negative income category rows (such as Interest on a deposit maturity).",
        _ when rawMessage.EndsWith("entries allow account postings only.", StringComparison.Ordinal) =>
            "Transfer, Card payment, and Investment entries can only move money between accounts (remove any category rows).",
        _ => "These posting rows cannot be saved together. Check that amounts add up to 0.00 and match the chosen entry kind.",
    };

    public static string? DefaultStatusDetail(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "The request was invalid. Please check your inputs and try again.",
        StatusCodes.Status404NotFound => "The requested item could not be found.",
        StatusCodes.Status405MethodNotAllowed => "That action is not supported here.",
        StatusCodes.Status409Conflict => "This action conflicts with the current state. Refresh and try again.",
        StatusCodes.Status413PayloadTooLarge => "The uploaded file is larger than the allowed size limit.",
        StatusCodes.Status415UnsupportedMediaType => "That file or request format is not supported.",
        StatusCodes.Status429TooManyRequests => "Too many attempts. Please wait a bit before trying again.",
        StatusCodes.Status500InternalServerError => "Something went wrong while handling your request. Please try again.",
        StatusCodes.Status503ServiceUnavailable => "TrueTally is temporarily unavailable. Check Health for details.",
        _ => null,
    };
}
