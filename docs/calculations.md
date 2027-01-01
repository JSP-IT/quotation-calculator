# Calculation rules

This document defines how Quotation Calculator turns quotation rows into prices, discounts, VAT and profitability
figures. The rules are implemented in [`PricingEngine`](../src/QuotationCalculator.Core/Pricing/PricingEngine.cs)
and covered by the tests in [`tests/QuotationCalculator.Core.Tests`](../tests/QuotationCalculator.Core.Tests).

## Principles

- **Exact decimal arithmetic.** Every amount, quantity and percentage is a .NET `decimal` (28–29 significant
  digits, base 10). Floating-point numbers are never used, so 0.10 + 0.20 is exactly 0.30. SQLite stores the
  values as text, which keeps every digit.
- **Round once per defined step.** Amounts are rounded to the currency's minor unit (for example 0.01 EUR) at the
  steps listed below and nowhere else. Totals are sums of rounded figures, so the numbers on the quotation always
  add up.
- **Commercial rounding.** Halves are rounded away from zero: 0.125 → 0.13, −0.125 → −0.13.
- **All row values exclude VAT.** Unit costs, unit prices, discounts and row totals are net amounts; VAT is added
  at the end.
- **No built-in tax assumptions.** VAT rates are configured by the administrator. A new installation has no rates,
  and rows default to 0 % until rates are added. Each saved row keeps its own copy of the rate, so later changes to
  the configured rates do not alter saved quotations.

The currency's number of decimals (0–4, default 2) is a company setting and is copied to each quotation when it is
created.

## Step by step

Notation: `round()` rounds to the currency's minor unit with the rule above.

### 1. Unit price

Each row has a unit cost (purchase cost per unit) and one pricing method:

| Method | Unit price |
| --- | --- |
| Markup % | `round(unit cost × (1 + markup / 100))` |
| Margin % | `round(unit cost / (1 − margin / 100))` |
| Fixed price | the price entered |

A markup is the profit relative to the **cost**; a margin is the profit relative to the **price**. A 25 % markup
equals a 20 % margin. A margin of 100 % or more is impossible (the price would be infinite) and is rejected.

### 2. Row amounts

```
row cost      = round(unit cost × quantity)
row gross     = round(unit price × quantity)
row discount  = round(row gross × row discount % / 100)
row net       = row gross − row discount
subtotal      = Σ row net
```

### 3. Quotation discount

A quotation can have one discount on top of the row discounts:

- **Percentage:** `quotation discount = round(subtotal × percent / 100)`
- **Fixed amount (excl. VAT):** the amount entered, which may not exceed the subtotal.

`total excl. VAT = subtotal − quotation discount`

To calculate VAT and per-row profitability, the quotation discount is **allocated to the rows in proportion to
their net amounts** using the largest-remainder method: every row first gets its share rounded down to the minor
unit, and the cents left over go to the rows with the largest remainders (the earlier row wins a tie). The shares
therefore always add up to the discount exactly.

```
taxable amount of a row = row net − its share of the quotation discount
```

### 4. VAT

VAT is calculated **once per VAT rate**, on the sum of the taxable amounts of the rows with that rate, and then
rounded:

```
VAT for rate r = round(Σ taxable amounts at rate r × r / 100)
VAT total      = Σ VAT for each rate
total incl. VAT = total excl. VAT + VAT total
```

Calculating per rate rather than per row avoids rounding differences between the rows and the VAT breakdown on the
document. Rates are listed from the highest to the lowest.

### 5. Profitability

```
profit    = total excl. VAT − Σ row cost
margin %  = profit / total excl. VAT × 100     (not shown when the total is 0)
markup %  = profit / Σ row cost × 100          (not shown when the cost is 0)
```

The same formulas apply to each row, using its taxable amount (after its share of the quotation discount). A
negative profit is a **loss**; the editor and the dashboard flag it.

Percentages are kept exact internally and rounded to one decimal only for display.

### Margin indicator

The company settings define a **minimum** and a **target** margin (defaults 10 % and 25 %):

| Margin | Status |
| --- | --- |
| below 0 % | Loss |
| 0 % to below the minimum | Below minimum |
| minimum to below the target | Below target |
| target or more | On target |

The status is always shown as text and a symbol as well as a colour.

## Products from Price List Builder

With [Business Suite](../README.md#single-sign-on-and-business-suite), a row can be added from a price
list of Price List Builder. Its price arrives as an exact decimal string (never a floating-point number) together
with the list's VAT rate and whether the price includes VAT. The new row is an ordinary fixed-price row:

```
unit price = price                                   (price excludes VAT)
unit price = round(price × 100 / (100 + VAT rate))    (price includes VAT)
VAT rate   = the price list's rate, or the default rate when the list has none
unit cost  = 0                                       (the price list has no purchase costs)
```

`round()` is the rounding of the quotation's currency described above. **Example:** a consumer price of 4.90 at
25.5 % VAT gives 4.90 × 100 / 125.5 = 3.9043… → **3.90** excluding VAT. An item in another currency than the
quotation's cannot be added, and neither can a price that includes VAT without a VAT rate.

The row also remembers the price as the list gave it and whether it included VAT. A draft quotation compares them
with the price list's current ones: a different price, or a price that now includes VAT where it did not, is a
change. **Use the new price** sets the row as adding the product anew would (the fixed unit price from the formula
above and the list's VAT rate) and keeps its quantity, unit, unit cost, discount and description.

## Costs from Expense Calculator

*Import costs* sets the **unit cost** of a row, never its price. The price follows from the row's own pricing as described
above; a new row gets the company's default markup.

```
unit cost = cost                                      (the cost has no VAT, or the VAT stays in the cost)
unit cost = cost × 100 / (100 + VAT rate), 4 decimals  (the VAT is taken out)
```

The rounding is half away from zero. **Example:** 125.50 with 25.5 % VAT gives 125.50 × 100 / 125.5 = **100.00**. When a cost
includes VAT, the person chooses which one applies. The file and the rules of the import: [the unit cost file](unit-cost-file.md).

## Pricing scenarios

A scenario answers "what if" without changing the quotation:

- **Cost change %** multiplies every unit cost by `1 + change / 100` (kept to 4 decimals). Rows priced with a
  markup or margin follow the new cost; fixed prices stay as they are, so their margin changes.
- **Price change %** multiplies every unit price (after the step above) by `1 + change / 100`, rounded.
- **Discount**, optionally, replaces the quotation discount.

Each scenario is then calculated with exactly the same rules as the quotation. Changes are limited to −99 %…+1000 %.

## Expected income for Cashflow Planner

This is about the forecast in Business Suite. From [the file](../README.md#the-data-as-a-file) that an administrator
downloads, Cashflow Planner works out the dates itself, with a payment term that is chosen there.

With [Business Suite](../README.md#expected-income-in-cashflow-planner), Cashflow Planner shows the money that
the quotations are expected to bring. Each sent quotation that has not expired and each accepted quotation is one
payment in, in the company's currency:

```
amount       = total incl. VAT, calculated from the rows as above, rounded to the cent
VAT          = the VAT in it (Σ over rates), rounded to the cent
payment term = the days that the terms state (see below), otherwise 14 days
expected day = acceptance day + payment term
```

- **Acceptance day.** For an accepted quotation, the day its status was set to accepted, in the server's time zone
  (for a quotation accepted before version 0.4.0, which did not store the time, its issue date). For a sent
  quotation, the last day of its validity: the latest day the customer can accept it.
- **Payment term.** The first payment term that the quotation's terms state, in English or Finnish and in any case:
  "14 days net", "net 30", "payment term 14 days", "terms of payment: 30 days", "14 päivää netto", "14 pv netto",
  "netto 14 pv", "maksuehto 14 päivää" or "maksuaika 21 pv". A number above 365 is not taken as a payment term.
  Without one, 14 days.
- **Not included.** Drafts, rejected quotations, sent quotations whose validity has ended, quotations in another
  currency than the company's (they are not converted) and quotations with a total of zero. Nor is a quotation from
  which a contract draft was made in Contract Reminder (it stores the link to the draft), whatever its status: the
  contract there carries the payments from then on, in Contract Reminder's own answer to Cashflow Planner, so the
  same income is not counted twice. A quotation with invoice drafts is included with its whole total: Invoicing tells
  Cashflow Planner which part its issued invoices cover.
- A quotation has no delivery date or instalments, so its whole total is one payment. Delivery promises in the
  terms (such as "within 3–4 weeks") are not read.

**Example:** the sample "Meeting room renovation" (sent, valid for 30 days, "Payment term 14 days net") is expected
44 days after its issue date: 6 615.26 including VAT 1 344.14.

## Invoice drafts of some rows

An invoice draft in Invoicing has the chosen rows with their unit price, quantity and row discount as above, and one row
for each VAT rate with the chosen rows' share of the quotation discount as a negative price. The shares are those of the
whole quotation, already allocated to the cent, so they do not depend on which rows are chosen together: drafts that
have every row once add up to the total of the quotation excluding VAT. VAT is rounded on each invoice, so its sum may differ by
a cent from the VAT of the quotation.

**Example:** 1 000.00 and 550.00 at 24 % and 50.00 at 13.5 %, with 10 % off the whole. A draft of the last two rows has the
discount rows −55.00 at 24 % and −5.00 at 13.5 %: 540.00 excluding VAT, VAT 118.80 + 6.08, 664.88 including VAT.

## Validation

Every value is checked before anything is calculated or saved:

| Value | Rule |
| --- | --- |
| Quantity | greater than 0, at most 10 000 000, at most 4 decimals |
| Unit cost, fixed price, fixed discount | 0 to 1 000 000 000, at most 4 decimals |
| Markup | −100 % to 100 000 % |
| Margin | −1 000 % to 99.99 % |
| Row discount, quotation discount % | 0 % to 100 % |
| VAT rate | 0 % to 100 %, at most 4 decimals |
| Fixed quotation discount | not more than the subtotal |
| Rows per quotation | at most 500 |

Errors are reported per field (for example "Row 2, Quantity: must be greater than zero") in Finnish or English.

## Worked example

The sample quotation "Meeting room renovation" (EUR, 2 decimals, VAT 25.5 %, quotation discount 5 %):

| Row | Cost per unit | Pricing | Unit price | Qty | Gross | Row discount | Net |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Acoustic wall panels | 38.90 | markup 35 % | 38.90 × 1.35 = 52.515 → **52.52** | 24 | 1 260.48 | – | 1 260.48 |
| Meeting table | 1 180.00 | margin 22 % | 1 180 / 0.78 = 1 512.8205 → **1 512.82** | 1 | 1 512.82 | – | 1 512.82 |
| Meeting chairs | 142.50 | markup 30 % | **185.25** | 10 | 1 852.50 | 10 % = 185.25 | 1 667.25 |
| Installation | 34.00 | fixed | **62.00** | 14 | 868.00 | – | 868.00 |
| Delivery | 180.00 | fixed | **240.00** | 1 | 240.00 | – | 240.00 |

```
subtotal            = 1 260.48 + 1 512.82 + 1 667.25 + 868.00 + 240.00 = 5 548.55
quotation discount  = round(5 548.55 × 5 %) = round(277.4275)           =   277.43
total excl. VAT     = 5 548.55 − 277.43                                 = 5 271.12
VAT 25.5 %          = round(5 271.12 × 0.255) = round(1 344.1356)       = 1 344.14
total incl. VAT     = 5 271.12 + 1 344.14                               = 6 615.26

costs               = 933.60 + 1 180.00 + 1 425.00 + 476.00 + 180.00    = 4 194.60
profit              = 5 271.12 − 4 194.60                               = 1 076.52
margin              = 1 076.52 / 5 271.12                               = 20.4 %  (below the 25 % target)
markup              = 1 076.52 / 4 194.60                               = 25.7 %
```

### Discount allocation example

A fixed quotation discount of 10.00 over three rows with net amounts 10.00, 10.00 and 10.00: each share is
3.333…, rounded down to 3.33, leaving 0.01. The remainders are equal, so the first row gets it: **3.34 + 3.33 +
3.33 = 10.00**.

### Mixed VAT rates

Rows of 100.00 at 25.5 % and 50.00 at 14 % with a 10 % quotation discount (15.00): the discount is allocated 10.00
and 5.00, so the taxable amounts are 90.00 and 45.00. VAT is 22.95 + 6.30 = 29.25 and the total incl. VAT is
135.00 + 29.25 = **164.25**.

### Negative margin

A row with a unit cost of 100.00 sold at a fixed price of 90.00 has a profit of −10.00 and a margin of −11.1 %.
The quotation can still be saved and printed; the editor shows "Loss", and while the quotation is a draft or sent
the dashboard lists it under "Margin needs attention" (as it does any open quotation below the minimum margin).
