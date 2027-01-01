namespace QuotationCalculator.Web.Services;

/// <summary>Outcome of an operation. Errors are (field, code) pairs that the UI translates.</summary>
public sealed record ServiceResult(IReadOnlyList<FieldError> Errors)
{
    public static ServiceResult Ok { get; } = new([]);

    public bool Succeeded => Errors.Count == 0;

    public static ServiceResult Fail(string field, string code) => new([new FieldError(field, code)]);
}

public sealed record ServiceResult<T>(T? Value, IReadOnlyList<FieldError> Errors)
{
    public bool Succeeded => Errors.Count == 0;

    public static ServiceResult<T> Success(T value) => new(value, []);

    public static ServiceResult<T> Fail(string field, string code) => new(default, [new FieldError(field, code)]);

    public static ServiceResult<T> Fail(IReadOnlyList<FieldError> errors) => new(default, errors);
}

public sealed record FieldError(string Field, string Code);

/// <summary>Error codes shared by the services. Translations are under "error.{code}".</summary>
public static class ErrorCodes
{
    public const string Required = "required";
    public const string TooLong = "too_long";
    public const string InvalidEmail = "invalid_email";
    public const string Duplicate = "duplicate";
    public const string NotFound = "not_found";
    public const string Concurrency = "concurrency";
    public const string PasswordTooShort = "password_too_short";
    public const string PasswordTooLong = "password_too_long";
    public const string PasswordMismatch = "password_mismatch";
    public const string WrongPassword = "wrong_password";
    public const string WrongCode = "wrong_code";
    public const string LastAdmin = "last_admin";
    public const string InUse = "in_use";
    public const string OutOfRange = "out_of_range";
    public const string InvalidFormat = "invalid_format";
    public const string FileTooLarge = "file_too_large";
    public const string UnsupportedImage = "unsupported_image";
    public const string NotAllowed = "not_allowed";
    public const string NotDraft = "not_draft";
    public const string OtherCurrency = "other_currency";
    public const string NothingChosen = "nothing_chosen";
    public const string RowChosenTwice = "row_chosen_twice";
    public const string AlreadyImported = "already_imported";
    public const string VatNotChosen = "vat_not_chosen";
    public const string VatRateUnknown = "vat_rate_unknown";
    public const string NoRows = "no_rows";
    public const string DraftAlreadyUsed = "draft_already_used";
}

internal static class Check
{
    public static void Required(List<FieldError> errors, string field, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new(field, ErrorCodes.Required));
        }
        else if (value.Length > maxLength)
        {
            errors.Add(new(field, ErrorCodes.TooLong));
        }
    }

    public static void Length(List<FieldError> errors, string field, string? value, int maxLength)
    {
        if (value is not null && value.Length > maxLength)
        {
            errors.Add(new(field, ErrorCodes.TooLong));
        }
    }

    public static void Email(List<FieldError> errors, string field, string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add(new(field, ErrorCodes.Required));
            }

            return;
        }

        if (value.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var parsed) || parsed.Address != value.Trim())
        {
            errors.Add(new(field, ErrorCodes.InvalidEmail));
        }
    }
}
