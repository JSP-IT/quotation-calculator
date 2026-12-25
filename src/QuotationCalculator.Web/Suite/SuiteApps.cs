namespace QuotationCalculator.Web.Suite;

/// <summary>The apps of JSP-IT Business Suite, by their ids, for naming where a record came from.</summary>
public static class SuiteApps
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["business-calendar"] = "Business Calendar",
        ["business-checklists"] = "Business Checklists",
        ["cashflow-planner"] = "Cashflow Planner",
        ["contract-reminder"] = "Contract Reminder",
        ["document-expiry-tracker"] = "Document Expiry Tracker",
        ["employee-onboarding"] = "Employee Onboarding",
        ["equipment-checkout"] = "Equipment Checkout",
        ["handover-log"] = "Handover Log",
        ["meeting-minutes"] = "Meeting Minutes",
        ["office-booking"] = "Office Booking",
        ["price-list-builder"] = "Price List Builder",
        ["quotation-calculator"] = "Quotation Calculator",
        ["staff-manager"] = "JSP-StaffManager",
        ["timesheet"] = "JSP-Timesheet",
    };

    /// <summary>The app's name, or its id for an app that is not in the list.</summary>
    public static string Name(string app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return Names.TryGetValue(app, out var name) ? name : app;
    }
}
