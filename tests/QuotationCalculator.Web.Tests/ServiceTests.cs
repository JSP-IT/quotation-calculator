namespace QuotationCalculator.Web.Tests;

public sealed class CustomerAndSettingsTests : IAsyncLifetime
{
    private readonly TestServices s = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => s.DisposeAsync();

    [Fact]
    public async Task Customers_are_validated()
    {
        var result = await s.Customers.SaveAsync(new Customer { Name = "", Email = "not-an-email", Language = "sv" }, TestContext.Current.CancellationToken);
        Assert.Equivalent(
            new[] { new FieldError("Name", ErrorCodes.Required), new FieldError("Email", ErrorCodes.InvalidEmail), new FieldError("Language", ErrorCodes.OutOfRange) },
            result.Errors);
    }

    [Fact]
    public async Task A_customer_with_quotations_cannot_be_deleted()
    {
        var customer = (await s.Customers.SaveAsync(new Customer { Name = "Acme Oy", Language = "fi" }, TestContext.Current.CancellationToken)).Value!;
        var quote = TestServices.SampleQuote();
        quote.CustomerId = customer.Id;
        var quoteId = (await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken)).Value;

        Assert.Equal(ErrorCodes.InUse, Assert.Single((await s.Customers.DeleteAsync(customer.Id, TestContext.Current.CancellationToken)).Errors).Code);

        await s.Quotes.DeleteAsync(quoteId, TestContext.Current.CancellationToken);
        Assert.True((await s.Customers.DeleteAsync(customer.Id, TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal(ErrorCodes.NotFound, Assert.Single((await s.Customers.DeleteAsync(customer.Id, TestContext.Current.CancellationToken)).Errors).Code);
    }

    [Fact]
    public async Task A_quotation_cannot_point_to_a_missing_customer()
    {
        var quote = TestServices.SampleQuote();
        quote.CustomerId = 999;
        Assert.Contains(new FieldError("CustomerId", ErrorCodes.NotFound), (await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken)).Errors);
    }

    [Theory]
    [InlineData("AccentColor", "blue")]
    [InlineData("CurrencyCode", "EURO")]
    [InlineData("QuoteNumberPrefix", "Q-")]
    public async Task Settings_reject_invalid_formats(string field, string value)
    {
        var settings = await s.Settings.GetAsync(TestContext.Current.CancellationToken);
        typeof(CompanySettings).GetProperty(field)!.SetValue(settings, value);
        Assert.Contains(new FieldError(field, ErrorCodes.InvalidFormat), (await s.Settings.SaveAsync(settings, TestContext.Current.CancellationToken)).Errors);
    }

    [Fact]
    public async Task Settings_reject_a_minimum_margin_above_the_target()
    {
        var settings = await s.Settings.GetAsync(TestContext.Current.CancellationToken);
        settings.TargetMarginPercent = 20m;
        settings.MinimumMarginPercent = 30m;
        Assert.Contains(new FieldError("MinimumMarginPercent", ErrorCodes.OutOfRange), (await s.Settings.SaveAsync(settings, TestContext.Current.CancellationToken)).Errors);
    }

    [Fact]
    public async Task Settings_detect_concurrent_changes()
    {
        var a = await s.Settings.GetAsync(TestContext.Current.CancellationToken);
        var b = await s.Settings.GetAsync(TestContext.Current.CancellationToken);
        Assert.True((await s.Settings.SaveAsync(a, TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal(ErrorCodes.Concurrency, Assert.Single((await s.Settings.SaveAsync(b, TestContext.Current.CancellationToken)).Errors).Code);
    }

    [Fact]
    public async Task Logos_must_be_small_png_or_jpeg_files_detected_from_their_content()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0];
        byte[] gif = "GIF89a"u8.ToArray();
        byte[] svg = "<svg onload=alert(1)>"u8.ToArray();

        Assert.True((await s.Settings.SetLogoAsync(png, TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal("image/png", (await s.Settings.GetAsync(TestContext.Current.CancellationToken)).LogoContentType);
        Assert.True((await s.Settings.SetLogoAsync(jpeg, TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal("image/jpeg", (await s.Settings.GetAsync(TestContext.Current.CancellationToken)).LogoContentType);
        Assert.Equal(ErrorCodes.UnsupportedImage, (await s.Settings.SetLogoAsync(gif, TestContext.Current.CancellationToken)).Errors[0].Code);
        Assert.Equal(ErrorCodes.UnsupportedImage, (await s.Settings.SetLogoAsync(svg, TestContext.Current.CancellationToken)).Errors[0].Code);
        Assert.Equal(ErrorCodes.FileTooLarge, (await s.Settings.SetLogoAsync(new byte[SettingsService.MaxLogoBytes + 1], TestContext.Current.CancellationToken)).Errors[0].Code);

        await s.Settings.RemoveLogoAsync(TestContext.Current.CancellationToken);
        Assert.Null((await s.Settings.GetAsync(TestContext.Current.CancellationToken)).Logo);
    }

    [Fact]
    public async Task Vat_rates_are_configurable_and_only_one_is_the_default()
    {
        Assert.Empty(await s.Settings.GetVatRatesAsync(ct: TestContext.Current.CancellationToken)); // nothing is assumed

        var general = (await s.Settings.SaveVatRateAsync(new VatRate { Name = "Standard", RatePercent = 20m, IsDefault = true }, TestContext.Current.CancellationToken)).Value!;
        var reduced = (await s.Settings.SaveVatRateAsync(new VatRate { Name = "Reduced", RatePercent = 7.7m, IsDefault = true }, TestContext.Current.CancellationToken)).Value!;
        var rates = await s.Settings.GetVatRatesAsync(ct: TestContext.Current.CancellationToken);

        Assert.Equal([general.Id, reduced.Id], rates.Select(r => r.Id));
        Assert.Equal(reduced.Id, Assert.Single(rates, r => r.IsDefault).Id);

        var invalid = await s.Settings.SaveVatRateAsync(new VatRate { Name = "Bad", RatePercent = 100.5m }, TestContext.Current.CancellationToken);
        Assert.Contains(new FieldError("RatePercent", QuoteValidator.Codes.OutOfRange), invalid.Errors);
        var tooPrecise = await s.Settings.SaveVatRateAsync(new VatRate { Name = "Bad", RatePercent = 7.12345m }, TestContext.Current.CancellationToken);
        Assert.Contains(new FieldError("RatePercent", QuoteValidator.Codes.TooManyDecimals), tooPrecise.Errors);
    }

    [Fact]
    public async Task Deleting_a_vat_rate_does_not_change_saved_quotations()
    {
        var rate = (await s.Settings.SaveVatRateAsync(new VatRate { Name = "Old", RatePercent = 24m }, TestContext.Current.CancellationToken)).Value!;
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, TestContext.Current.CancellationToken)).Value;
        await s.Settings.DeleteVatRateAsync(rate.Id, TestContext.Current.CancellationToken);

        var quote = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);
        Assert.All(quote!.Lines, l => Assert.Equal(24m, l.VatRatePercent));
        Assert.Equal(1729.80m, QuoteMapper.TryCalculate(quote).Result!.TotalIncludingVat);
    }
}

public sealed class UserServiceTests : IAsyncLifetime
{
    private readonly TestServices s = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => s.DisposeAsync();

    private Task<ServiceResult<AppUser>> Create(string email = "anna@example.com", UserRole role = UserRole.User, string password = "correct horse battery") =>
        s.Users.CreateAsync(new UserInput(email, "Anna", role, password), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Creates_users_with_hashed_passwords_and_normalised_email()
    {
        var user = (await Create("  Anna@Example.COM ")).Value!;
        Assert.Equal("anna@example.com", user.Email);
        Assert.DoesNotContain("correct horse", user.PasswordHash, StringComparison.Ordinal);
        Assert.Equal(SignInOutcome.Success, (await s.Users.SignInAsync("ANNA@example.com", "correct horse battery", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Rejects_duplicates_short_passwords_and_invalid_email()
    {
        await Create();
        Assert.Contains(new FieldError("Email", ErrorCodes.Duplicate), (await Create()).Errors);
        Assert.Contains(new FieldError("Password", ErrorCodes.PasswordTooShort), (await Create("b@example.com", password: "short")).Errors);
        Assert.Contains(new FieldError("Email", ErrorCodes.InvalidEmail), (await Create("nope")).Errors);
    }

    [Fact]
    public async Task Locks_the_account_after_repeated_failures()
    {
        await Create();
        for (var i = 0; i < UserService.MaxFailedSignIns - 1; i++)
        {
            Assert.Equal(SignInOutcome.InvalidCredentials, (await s.Users.SignInAsync("anna@example.com", "wrong", TestContext.Current.CancellationToken)).Outcome);
        }

        Assert.Equal(SignInOutcome.LockedOut, (await s.Users.SignInAsync("anna@example.com", "wrong", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(SignInOutcome.LockedOut, (await s.Users.SignInAsync("anna@example.com", "correct horse battery", TestContext.Current.CancellationToken)).Outcome);

        s.Clock.Now += UserService.LockoutDuration + TimeSpan.FromSeconds(1);
        Assert.Equal(SignInOutcome.Success, (await s.Users.SignInAsync("anna@example.com", "correct horse battery", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Unknown_and_inactive_users_cannot_sign_in()
    {
        var user = (await Create()).Value!;
        Assert.Equal(SignInOutcome.InvalidCredentials, (await s.Users.SignInAsync("ghost@example.com", "whatever-password", TestContext.Current.CancellationToken)).Outcome);
        await Create("admin@example.com", UserRole.Admin);
        Assert.True((await s.Users.SetActiveAsync(user.Id, false, TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal(SignInOutcome.InvalidCredentials, (await s.Users.SignInAsync("anna@example.com", "correct horse battery", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Changes_to_a_user_invalidate_existing_sessions()
    {
        var user = (await Create()).Value!;
        await Create("admin@example.com", UserRole.Admin);
        Assert.NotNull(await s.Users.ValidateSessionAsync(user.Id, user.SecurityStamp, TestContext.Current.CancellationToken));

        await s.Users.ResetPasswordAsync(user.Id, "another long password", TestContext.Current.CancellationToken);

        Assert.Null(await s.Users.ValidateSessionAsync(user.Id, user.SecurityStamp, TestContext.Current.CancellationToken));
        Assert.Equal(SignInOutcome.Success, (await s.Users.SignInAsync("anna@example.com", "another long password", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Changing_the_own_password_requires_the_current_one()
    {
        var user = (await Create()).Value!;
        var wrong = await s.Users.ChangePasswordAsync(user.Id, "nope", "new long password", "new long password", TestContext.Current.CancellationToken);
        Assert.Contains(new FieldError("CurrentPassword", ErrorCodes.WrongPassword), wrong.Errors);
        var mismatch = await s.Users.ChangePasswordAsync(user.Id, "correct horse battery", "new long password", "different", TestContext.Current.CancellationToken);
        Assert.Contains(new FieldError("Confirmation", ErrorCodes.PasswordMismatch), mismatch.Errors);
        Assert.True((await s.Users.ChangePasswordAsync(user.Id, "correct horse battery", "new long password", "new long password", TestContext.Current.CancellationToken)).Succeeded);
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_be_demoted_or_deactivated()
    {
        var admin = (await Create("admin@example.com", UserRole.Admin)).Value!;
        Assert.Equal(ErrorCodes.LastAdmin, (await s.Users.SetRoleAsync(admin.Id, UserRole.User, TestContext.Current.CancellationToken)).Errors[0].Code);
        Assert.Equal(ErrorCodes.LastAdmin, (await s.Users.SetActiveAsync(admin.Id, false, TestContext.Current.CancellationToken)).Errors[0].Code);

        await Create("second@example.com", UserRole.Admin);
        Assert.True((await s.Users.SetRoleAsync(admin.Id, UserRole.User, TestContext.Current.CancellationToken)).Succeeded);
    }

    [Fact]
    public async Task The_first_administrator_can_be_created_only_once()
    {
        Assert.True((await s.Users.CreateFirstAdminAsync(new UserInput("a@example.com", "A", UserRole.User, "long enough pw"), TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal(UserRole.Admin, (await s.Users.ListAsync(TestContext.Current.CancellationToken)).Single().Role);
        Assert.False((await s.Users.CreateFirstAdminAsync(new UserInput("b@example.com", "B", UserRole.Admin, "long enough pw"), TestContext.Current.CancellationToken)).Succeeded);
    }
}
