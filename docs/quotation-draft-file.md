# The quotation draft file

A small JSON file that takes a **draft of a quotation** from
[AI Workflow Toolkit](https://github.com/JSP-IT/ai-workflow-toolkit) here: what is to be done, how much of it, and for whom.
AI Workflow Toolkit is not a part of Business Suite, and neither application needs the other. A person saves the file in one
and opens it in the other. Nothing is sent over a network, nothing is sent back, and there is no setting for it.

**The file has no prices and no costs.** They are decided here, by a person. Opening a file makes at most a draft
quotation. It is never sent or accepted by the import.

The example [quotation-draft-v1.json](quotation-draft-v1.json) is read by the tests.

## Version 1

UTF-8, with or without a byte order mark. At most **1 MB** (1 048 576 bytes).

```json
{
  "format": "business-suite/quotation-draft",
  "version": 1,
  "source": "ai-workflow-toolkit",
  "exportedAt": "2027-01-15T09:30:00Z",
  "id": "01a2d2ae-24a3-7e3a-a608-aedf9b08b2d3",
  "title": "Website with online orders",
  "customer": "Green Valley Bakery",
  "description": "A new website with online orders for the bakery.",
  "deadline": "2027-02-26",
  "rows": [
    { "description": "Design and building of the website", "kind": "hour", "quantity": "40", "unit": "h" }
  ]
}
```

| Field | Type | Meaning and limits |
| --- | --- | --- |
| `format` | string | Always `business-suite/quotation-draft` |
| `version` | number | `1`. Another version is refused |
| `source` | string | The application that made the file, always `ai-workflow-toolkit` |
| `exportedAt` | string | When the file was saved, ISO 8601 with a time zone |
| `id` | string | **The identifier of the draft**, by which the same draft is recognised when it is opened again. 1–80 letters, digits and `_ . : -` |
| `title` | string | 1–200 characters on one line |
| `customer` | string | The customer's name as text, 0–200 characters on one line |
| `description` | string | 0–4000 characters, line breaks allowed |
| `deadline` | string or null | A day, `YYYY-MM-DD` |
| `rows` | array | 1–100 rows |
| `rows[].description` | string | 1–300 characters on one line |
| `rows[].kind` | string | `hour` (working hours) or `unit` (anything else that is counted) |
| `rows[].quantity` | string | A decimal as a string with a point: greater than 0, at most 1000000, at most 3 decimals. Never a JSON number |
| `rows[].unit` | string | The unit as text, 1–20 characters |

- Unknown fields are ignored, so that version 1 can grow. A change that an older reader would misunderstand gets a new
  `version`. A missing `customer` or `description` is read as empty and a missing `deadline` as `null`; the other fields are needed.
- Texts have no control characters, apart from line breaks and tabs in `description`. They are only ever shown as text.
- Lengths are counted as JavaScript and .NET count them (UTF-16 code units).

## Opening a file

**Quotations → Open a draft file.** Everyone who can make a quotation can do it.

1. **Choose the file.** It is checked completely before anything is shown. A file with any mistake is refused as a whole,
   with the place of the mistake. Every text that the format allows fits in a quotation, so nothing is ever shortened.
2. **Check and correct.** Nothing is saved yet. The page shows:

   | In the quotation | From the file |
   | --- | --- |
   | Title | `title` |
   | Customer | **Nobody is chosen.** The name of the file is shown, and when exactly one customer has the same name, a button offers it. A customer is never added by the import. The quotation can also be made without a customer |
   | Introduction, printed on the quotation | `description` |
   | Internal notes, never printed | That the quotation was made from a draft, `customer` and `deadline` |
   | Rows | `description`, `quantity` and `unit`. An `hour` becomes a labour row and a `unit` a product row; the type can be changed |

   All the texts, types and quantities can be corrected, and rows can be left out.
3. **Make a draft quotation.** The button saves all the chosen rows, or nothing. The quotation gets the next number, today's
   date and the validity, terms and currency of the settings, and the document language of the customer, as one made by hand.

**The deadline** is the day that the customer hopes for, not a promise and not the validity of the quotation. It goes to
the internal notes, so that it is not printed on the quotation by surprise. Write it in the introduction if you want to promise it.

**Prices.** Every row starts as a new row made by hand does: cost 0, the default VAT rate, and the default markup of the
settings, or a fixed price of 0 for labour. Its price is therefore 0. The preview says so, and the quotation tells how many
rows still have no price until all of them have one, or until it is saved as sent. Nothing stops a person from sending a
row without a price, because a row can be free of charge on purpose.

**Opening the same draft again.** The quotation remembers the `id` of its draft. The page then shows what has been made from it,
with links, and makes another one only when you tick *Make another quotation from the same draft*. The server checks
this too, also when two people press the button at the same moment. A duplicate of the quotation is not counted as made from the draft,
and a deleted quotation is forgotten. The source is kept when the data is moved to another installation.

The file works the same in every operating mode, also in isolated mode.
