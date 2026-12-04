namespace QuotationCalculator.Web.Tests;

public sealed class QuoteServiceTests : IAsyncLifetime
{
    private readonly TestServices s = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => s.DisposeAsync();

    [Fact]
    public async Task Saving_numbers_quotations_per_year_and_caches_the_totals()
    {
        var first = await s.Quotes.SaveAsync(TestServices.SampleQuote(), userId: null, TestContext.Current.CancellationToken);
        var second = await s.Quotes.SaveAsync(TestServices.SampleQuote("Second"), userId: null, TestContext.Current.CancellationToken);
        var nextYear = TestServices.SampleQuote("Next year");
        nextYear.IssueDate = new DateOnly(2027, 1, 2);
        nextYear.ValidUntil = new DateOnly(2027, 2, 1);
        var third = await s.Quotes.SaveAsync(nextYear, userId: null, TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded && second.Succeeded && third.Succeeded);
        var q1 = await s.Quotes.GetAsync(first.Value, TestContext.Current.CancellationToken);
        Assert.Equal("Q-2026-0001", q1!.Number);
        Assert.Equal("Q-2026-0002", (await s.Quotes.GetAsync(second.Value, TestContext.Current.CancellationToken))!.Number);
        Assert.Equal("Q-2027-0001", (await s.Quotes.GetAsync(third.Value, TestContext.Current.CancellationToken))!.Number);

        // 4 × 250.00 + 10 × 55.00 = 1 550.00; −10 % = 1 395.00; cost 1 100.00; VAT 24 % = 334.80.
        Assert.Equal(1395.00m, q1.NetTotal);
        Assert.Equal(1729.80m, q1.TotalIncludingVat);
        Assert.Equal(295.00m, q1.Profit);
        Assert.Equal(21.147m, Math.Round(q1.MarginPercent!.Value, 3));
        Assert.Equal(["Cabinets", "Installation"], q1.Lines.Select(l => l.Description));
    }

    [Fact]
    public async Task Invalid_quotations_are_rejected_with_field_errors()
    {
        var quote = TestServices.SampleQuote(" ");
        quote.Lines[1].Quantity = 0m;
        quote.Lines[0].Description = "";
        quote.ValidUntil = quote.IssueDate.AddDays(-1);

        var result = await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains(new FieldError("Title", ErrorCodes.Required), result.Errors);
        Assert.Contains(new FieldError("ValidUntil", ErrorCodes.OutOfRange), result.Errors);
        Assert.Contains(new FieldError("Lines[0].Description", QuoteValidator.Codes.Required), result.Errors);
        Assert.Contains(new FieldError("Lines[1].Quantity", QuoteValidator.Codes.MustBePositive), result.Errors);
        Assert.Empty(await s.Quotes.ListAsync(ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_fixed_discount_larger_than_the_rows_is_rejected()
    {
        var quote = TestServices.SampleQuote();
        quote.DiscountType = DiscountType.Amount;
        quote.DiscountValue = 1550.01m;
        var result = await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken);
        Assert.Contains(new FieldError("Discount.Value", QuoteValidator.Codes.ExceedsSubtotal), result.Errors);
    }

    [Fact]
    public async Task Concurrent_edits_are_detected()
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, TestContext.Current.CancellationToken)).Value;
        var alice = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);
        var bob = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);

        alice!.Title = "Alice";
        Assert.True((await s.Quotes.SaveAsync(alice, null, TestContext.Current.CancellationToken)).Succeeded);
        bob!.Title = "Bob";
        var conflict = await s.Quotes.SaveAsync(bob, null, TestContext.Current.CancellationToken);

        Assert.Equal(ErrorCodes.Concurrency, Assert.Single(conflict.Errors).Code);
        Assert.Equal("Alice", (await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken))!.Title);
    }

    [Fact]
    public async Task Editing_replaces_rows_and_scenarios()
    {
        var id = (await s.Quotes.SaveAsync(TestServices.SampleQuote(), null, TestContext.Current.CancellationToken)).Value;
        var quote = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);
        quote!.Lines.RemoveAt(0);
        quote.Lines[0].SortOrder = 0;
        quote.Scenarios.Add(new QuoteScenario { Name = "Costs +5 %", CostChangePercent = 5m });
        Assert.True((await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken)).Succeeded);

        var saved = await s.Quotes.GetAsync(id, TestContext.Current.CancellationToken);
        Assert.Equal("Installation", Assert.Single(saved!.Lines).Description);
        Assert.Equal("Costs +5 %", Assert.Single(saved.Scenarios).Name);
        Assert.Equal(495.00m, saved.NetTotal); // 550.00 − 10 %
    }

    [Fact]
    public async Task Duplicating_creates_a_new_draft_with_the_same_rows()
    {
        var original = TestServices.SampleQuote();
        original.Status = QuoteStatus.Accepted;
        original.Scenarios.Add(new QuoteScenario { Name = "S", PriceChangePercent = -2m });
        var id = (await s.Quotes.SaveAsync(original, null, TestContext.Current.CancellationToken)).Value;
        s.Clock.Now = s.Clock.Now.AddDays(10);

        var copyId = (await s.Quotes.DuplicateAsync(id, null, "(copy)", TestContext.Current.CancellationToken)).Value;
        var copy = await s.Quotes.GetAsync(copyId, TestContext.Current.CancellationToken);

        Assert.NotEqual(id, copyId);
        Assert.Equal("Q-2026-0002", copy!.Number);
        Assert.Equal("Kitchen renovation (copy)", copy.Title);
        Assert.Equal(QuoteStatus.Draft, copy.Status);
        Assert.Equal(new DateOnly(2026, 3, 25), copy.IssueDate);
        Assert.Equal(new DateOnly(2026, 4, 24), copy.ValidUntil);
        Assert.Equal(2, copy.Lines.Count);
        Assert.Single(copy.Scenarios);
        Assert.Equal(1395.00m, copy.NetTotal);
        Assert.NotEqual(original.ConcurrencyStamp, copy.ConcurrencyStamp);
    }

    [Fact]
    public async Task Search_and_status_filter()
    {
        var customer = (await s.Customers.SaveAsync(new Customer { Name = "Acme Oy", Language = "fi" }, TestContext.Current.CancellationToken)).Value!;
        var a = TestServices.SampleQuote("Office chairs");
        a.CustomerId = customer.Id;
        var b = TestServices.SampleQuote("Warehouse shelving");
        b.Status = QuoteStatus.Sent;
        await s.Quotes.SaveAsync(a, null, TestContext.Current.CancellationToken);
        await s.Quotes.SaveAsync(b, null, TestContext.Current.CancellationToken);

        Assert.Equal("Office chairs", Assert.Single(await s.Quotes.ListAsync("acme", ct: TestContext.Current.CancellationToken)).Title);
        Assert.Equal("Warehouse shelving", Assert.Single(await s.Quotes.ListAsync("shelv", ct: TestContext.Current.CancellationToken)).Title);
        Assert.Equal("Warehouse shelving", Assert.Single(await s.Quotes.ListAsync(status: QuoteStatus.Sent, ct: TestContext.Current.CancellationToken)).Title);
        Assert.Single(await s.Quotes.ListAsync("2026-0001", ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Dashboard_sums_open_and_accepted_quotations_and_flags_low_margins()
    {
        var sent = TestServices.SampleQuote("Sent");
        sent.Status = QuoteStatus.Sent;
        var accepted = TestServices.SampleQuote("Accepted");
        accepted.Status = QuoteStatus.Accepted;
        var expired = TestServices.SampleQuote("Expired");
        expired.Status = QuoteStatus.Sent;
        expired.IssueDate = new DateOnly(2026, 1, 1);
        expired.ValidUntil = new DateOnly(2026, 1, 31);
        var lowMargin = TestServices.SampleQuote("Low margin");
        lowMargin.DiscountValue = 25m; // 1 162.50 vs cost 1 100.00 → 5.4 %
        foreach (var q in new[] { sent, accepted, expired, lowMargin })
        {
            Assert.True((await s.Quotes.SaveAsync(q, null, TestContext.Current.CancellationToken)).Succeeded);
        }

        var stats = await s.Quotes.GetDashboardAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1395.00m, stats.OpenValue); // the expired quotation is not open
        Assert.Equal(1395.00m, stats.AcceptedValueThisYear);
        Assert.Equal(1, stats.ExpiredCount);
        Assert.Equal(2, stats.CountByStatus[QuoteStatus.Sent]);
        Assert.Equal("Low margin", Assert.Single(stats.LowMargin).Title);
        Assert.Equal(21.147m, Math.Round(stats.AverageMargin!.Value, 3));
    }

    [Fact]
    public async Task New_quotations_use_the_company_defaults()
    {
        var settings = await s.Settings.GetAsync(TestContext.Current.CancellationToken);
        settings.ValidityDays = 14;
        settings.CurrencyCode = "SEK";
        settings.DefaultTerms = "Net 30";
        settings.DefaultLanguage = "en";
        Assert.True((await s.Settings.SaveAsync(settings, TestContext.Current.CancellationToken)).Succeeded);

        var quote = await s.Quotes.NewAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new DateOnly(2026, 3, 15), quote.IssueDate);
        Assert.Equal(new DateOnly(2026, 3, 29), quote.ValidUntil);
        Assert.Equal(("SEK", "Net 30", "en"), (quote.CurrencyCode, quote.Terms, quote.Language));
    }

    [Fact]
    public async Task Deleting_removes_rows_and_scenarios()
    {
        var quote = TestServices.SampleQuote();
        quote.Scenarios.Add(new QuoteScenario { Name = "x" });
        var id = (await s.Quotes.SaveAsync(quote, null, TestContext.Current.CancellationToken)).Value;

        Assert.True(await s.Quotes.DeleteAsync(id, TestContext.Current.CancellationToken));
        Assert.False(await s.Quotes.DeleteAsync(id, TestContext.Current.CancellationToken));
        await using var db = await s.DbFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.QuoteLines);
        Assert.Empty(db.QuoteScenarios);
    }
}
