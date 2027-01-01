Quotation Calculator 0.15.0 starts a quotation from a draft that was written with a language model, after a person has checked it. The prices are always yours.

## Added

- **Open a draft file.** *Quotations → Open a draft file* reads a file that [AI Workflow Toolkit](https://github.com/JSP-IT/ai-workflow-toolkit) 0.4.0 has saved: the title, the customer's name, a description, a deadline and the rows with their quantities. You correct them, leave out rows and choose the customer, and only then is a draft quotation made.
- **The file never has prices.** The rows start at the price 0, and the quotation tells how many are missing until you have filled them in.
- The deadline and the customer's name of the draft go to the internal notes, which are never printed. The same draft makes a second quotation only when you ask for it.

AI Workflow Toolkit is optional. There is no connection and no setting: a person moves the file. The format is in [docs/quotation-draft-file.md](https://github.com/JSP-IT/quotation-calculator/blob/v0.15.0/docs/quotation-draft-file.md).

## Upgrading

Take a backup first, as before every update. Then pull the new image and restart the container, or replace the application. The database is updated by itself at the start. There are no new settings.

Business Suite 0.23.0 uses this version. Update there the whole suite as its README tells; an older suite stays with version 0.14.

See the [changelog](https://github.com/JSP-IT/quotation-calculator/blob/main/CHANGELOG.md) for details.
