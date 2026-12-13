using System.Text.RegularExpressions;

namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Redacts PII, payroll, banking, tax, credential, and financial details before sending text to external AI providers.
/// </summary>
public static partial class AiRedactionHelper
{
    public const int MaxPromptFieldLength = 2000;

    [GeneratedRegex(@"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:Bearer\s+[A-Za-z0-9\-._~+/]+=*|sk-[A-Za-z0-9\-_]{12,}|AIza[0-9A-Za-z\-_]{20,})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{5}[\s\-]?[0-9]{4}[\s\-]?[A-Z](?![A-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex PanTaxIdRegex();

    [GeneratedRegex(@"\b[A-Z]{4}0[A-Z0-9]{6}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex IfscRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"(?:₹|\$|€|£|\bINR\b|\bUSD\b|\bEUR\b|\bRS\.?)\s*\d[\d,]*(?:\.\d{1,4})?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex CurrencyAmountRegex();

    [GeneratedRegex(@"\b(?:salary|payroll|ctc|compensation|gross\s+pay|net\s+pay|employee\s+bank\s+details|bank\s+account|account\s+no\.?|account\s+number|a\s*/\s*c(?:\s+no\.?)?|routing\s+number|iban|tax\s+id|tin|aadhaar|aadhar|employee\s+id|emp\s+id|staff\s+id|employee\s+code)\s*(?:[:=\-#]\s*|\s+)[A-Za-z0-9\-*,./ ]{2,40}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex ConfidentialKeywordValueRegex();

    [GeneratedRegex(@"\b(?:EMP|STAFF|ECODE)(?:[\s\-_]?\d{3,10}|[\-_][A-Z0-9]{3,10})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex EmployeeCodeRegex();

    [GeneratedRegex(@"\b(?:\d{4}[ \-.]){3}\d{1,4}\b|\b\d{4}[ \-.]\d{6}[ \-.]\d{5}\b|\b(?:4\d{12}(?:\d{3})?|5[1-5]\d{14}|3[47]\d{13}|6(?:011|5\d{2})\d{12})\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex PaymentCardRegex();

    [GeneratedRegex(@"\b\d{4}[ \-]\d{4}[ \-]\d{4}\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex SpacedAccountRegex();

    [GeneratedRegex(@"(?:\+?\d{1,3}[\s\-.]?)?(?:\(?\d{3}\)?[\s\-.]?\d{3}[\s\-.]?\d{4}|\d{5}[\s\-.]?\d{5}|\d{4}[\s\-.]\d{3}[\s\-.]\d{3}|0?\d{2,4}[\s\-]\d{6,8})\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b\d{9,18}\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex LongNumericIdRegex();

    /// <summary>
    /// Redacts sensitive personal, financial, payroll, tax, and credential patterns and bounds length.
    /// </summary>
    public static string Redact(string? rawText, int maxLength = MaxPromptFieldLength)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        var text = rawText.Trim();
        text = SecretTokenRegex().Replace(text, "[REDACTED_SECRET]");
        text = EmailRegex().Replace(text, "[REDACTED_EMAIL]");
        text = ConfidentialKeywordValueRegex().Replace(text, "[REDACTED_CONFIDENTIAL]");
        text = EmployeeCodeRegex().Replace(text, "[REDACTED_EMPLOYEE_ID]");
        text = CurrencyAmountRegex().Replace(text, "[REDACTED_AMOUNT]");
        text = PanTaxIdRegex().Replace(text, "[REDACTED_TAX_ID]");
        text = IfscRegex().Replace(text, "[REDACTED_BANK_CODE]");
        text = SsnRegex().Replace(text, "[REDACTED_TAX_ID]");
        text = PaymentCardRegex().Replace(text, "[REDACTED_CARD]");
        text = SpacedAccountRegex().Replace(text, "[REDACTED_NUMBER]");
        text = PhoneRegex().Replace(text, "[REDACTED_PHONE]");
        text = LongNumericIdRegex().Replace(text, "[REDACTED_NUMBER]");

        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
