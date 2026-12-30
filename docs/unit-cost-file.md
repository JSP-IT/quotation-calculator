# The unit cost file

A small JSON file that takes **unit costs and hourly costs** from
[Expense Calculator](https://github.com/JSP-IT/expense-calculator) into a **draft quotation** here. A person saves it in
one application and chooses it in the other. Nothing is sent over a network, and neither application changes the other.

This page is the only definition of the format. The example [unit-costs-v1.json](unit-costs-v1.json) is the same file,
byte for byte, as `src/test/resources/unit-costs-v1.json` in Expense Calculator: that application's tests write it, and
the tests here import it. Both check its checksum, so that neither can change it alone.

## Version 1

UTF-8, with or without a byte order mark. At most **1 MB** (1 048 576 bytes) and **1 to 100 costs**.

| Field | Type | Meaning and limits |
| --- | --- | --- |
| `format` | string | Always `expense-calculator-unit-costs` |
| `formatVersion` | number | `1`. Another version is refused |
| `exportedAt` | string | When the file was made, ISO 8601 with a time zone: `2026-12-30T09:15:00Z` |
| `source.app` | string | The application that made the file, always `expense-calculator` |
| `source.appVersion` | string | Its version, 1–40 characters. For people, not used in the import |
| `source.scenario` | string | The scenario the costs were counted in, 1–120 characters |
| `currency` | string | ISO 4217 code in capitals. Expense Calculator always writes `EUR` |
| `costs[].id` | string | **The stable identifier of the cost.** It never changes when the cost is renamed or recalculated, and is not used again. 1–80 letters, digits and `_ . : -`; unique in the file. Expense Calculator writes a UUID |
| `costs[].name` | string | 1–120 characters |
| `costs[].kind` | string | `hour` (a working hour) or `unit` (a piece, a delivery, …) |
| `costs[].unit` | string | The unit as text, 1–20 characters. `h` for hours |
| `costs[].unitCost` | decimal | What one unit costs. Greater than 0, at most 1 000 000 000, at most 4 decimals |
| `costs[].tax.vatIncluded` | boolean | Whether `unitCost` includes the VAT of the purchases |
| `costs[].tax.vatRatePercent` | decimal or null | The one VAT rate of all the expenses, 0–100. `null` when they have different rates or the rate is not known |
| `costs[].calculation.method` | string | `monthlyCostPerUnit`: `monthlyCost` ÷ `unitsPerMonth` |
| `costs[].calculation.monthlyCost` | decimal | The monthly cost of the expenses, rounded to cents |
| `costs[].calculation.unitsPerMonth` | decimal | Hours or units in a month. Greater than 0, at most 10 000 000 |
| `costs[].calculation.expectedMonthlyRevenue` | decimal or null | The revenue that variable expenses were counted at; `null` without variable expenses |
| `costs[].calculation.expenses` | array of strings | The names of the expenses, 1–100 names of 1–120 characters |

- **Every field is present**, also when its value is `null`. Unknown fields are ignored, so that version 1 can grow
  without breaking older readers. A change that an older reader would misunderstand gets a new `formatVersion`.
- **Decimals are strings** with a point and without grouping (`"33.3571"`), never JSON numbers, so that no amount passes
  through floating point.
- `unitCost` is counted from the unrounded monthly cost and rounded once, half away from zero. Dividing the rounded
  `monthlyCost` can therefore differ in the last decimal.
- Texts have no control characters. They are only ever shown as text.
- **The file is about costs, never selling prices.** It has no price, markup or margin.
- The amounts of single expenses, such as one person's salary, are left out on purpose: only their names and the total are
  in the file. Think before you share a file with a cost that has only one expense.

### Tax

Expense Calculator counts the expenses of a **VAT-registered** business without VAT, because the business deducts it, and
writes `vatIncluded: false`. For a business that is **not VAT registered** the VAT is a real cost, and the file says
`vatIncluded: true`.

Costs in a quotation are without VAT. When a cost includes VAT, the person who imports it chooses what to do, and nothing
is assumed:

- **Keep the VAT in the cost**, when your company cannot deduct it.
- **Take the VAT out**, when it can: `unitCost × 100 ÷ (100 + vatRatePercent)`, rounded to 4 decimals, half away from zero.
  This needs `vatRatePercent`; a cost without it can only be imported as it is.

The VAT rate of the purchases is not the VAT rate of the sale. A new row gets the default VAT rate of the
settings, and an updated row keeps its own.

## The import

**Open a draft quotation → Import costs.** The quotation must be saved first.

1. **Choose the file.** It is checked completely before anything is shown. A file with any mistake is refused, with the
   place of the mistake, and nothing is imported.
2. **Preview.** Every cost shows its unit, amount, tax and calculation. For each one, choose:
   - **Add a new row**: the name, unit and cost of the file, quantity 1, and the default markup and VAT rate from the
     settings. A cost of an hour becomes a labour row, another unit a product row.
   - **Update a row** of the quotation: only the row's **cost** changes. The description, quantity, unit, pricing method,
     discount and VAT rate stay. With a markup or a margin the selling price follows the cost; a fixed price stays, and the
     margin changes. The preview shows the cost and the price before and after.
   - **Leave out**.
3. **Import.** Nothing changes before you press the button. All the choices are saved in one step, or none of them.

**Importing the same cost again.** The row remembers the identifier of its cost. In the same quotation:

| The quotation has a row of the cost, and | Suggested choice |
| --- | --- |
| the cost is the same | Leave out |
| the file has a new cost | Update that row |
| the cost of the row was changed by hand after the import | Leave out |
| the row's cost came from a newer file | Leave out |

A second row of the same cost is added only when you tick *Add a second row of the same cost*. The server checks this too.
The same cost in another quotation is not a duplicate.

**What is refused**: a quotation that is not a draft (the saved status counts, not the one chosen on the page), a
quotation that somebody else has saved meanwhile, another currency than the quotation's, two costs for one row, and
more than 500 rows. Importing needs a signed-in, active user, like editing a quotation. An import never sends or accepts a
quotation.

**What stays with the row**: the identifier, name, scenario, cost, tax, calculation and expense names of the file, and when
it was made and imported. The editor shows them under the row, and duplicating a quotation and moving the data to another
installation keep them. They are never printed on the PDF.
