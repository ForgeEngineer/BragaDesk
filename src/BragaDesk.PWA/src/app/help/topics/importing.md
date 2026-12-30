# Importing from Excel

You have a list of companies in Excel, or in another program? Bring it in once, instead of typing every company. In a team, only a manager can do this.

## Get your list ready

- The first line has the names of the columns. Use the names you like.
- Each next line is one company. Only the name of the company is needed.
- The file ends in .xlsx or .csv. It has {importRows lines} at most, and is not larger than {importMegabytes} MB.

Do you want to see how it can look? Press **Download an example file** on the page [Import companies](/companies/import). The companies in it are invented.

## Bring it in

1. Open [Companies](/companies) and press **Import**.
2. Press **Choose files**, or drop your files on the page. You can take several at once.
3. Does your file have several sheets? Choose one. A sheet called “All” is suggested, because it usually has the rows of all the others.
4. Look at each column. Next to it is an example from your list, and what it becomes here. Change what is wrong.
5. Write a tag if you like. Every company of the file gets it, so you find them again.
6. Press **Check the list**. You see how many companies and people will be added, what is skipped, and why.
7. Press **Import**. Before this, nothing is saved.
8. Press **See the new companies**.

## What the columns can become

- **Company**, **Website**, **City**, **State**, **ZIP code**, **Industry**, **Email** and **Phone** belong to the company.
- **Person name**, **Title**, **Person email**, **Person phone** and **LinkedIn** belong to somebody who works there.
- **Tag** is a word to find companies again. Several words can have a comma between them.
- **Note** keeps anything else you want to read later, with the name of the column in front.
- **Don't import** leaves the column out.

A ZIP code that starts with a zero often loses it in Excel. The app puts it back.

First and last name are in two columns? Choose **Person name** for both. A second phone or email of the same company goes into the note.

## Rows with errors

A row without a company name, or with a wrong email address, is left out. The others are added.

1. Press **Download the rows with errors**.
2. Open the file in Excel. The last column says what to fix.
3. Correct it, save it, and import that file.

## Good to know

- Companies you already have are skipped. Nothing you wrote is changed. So you can bring in the same list again without fear.
- A company with the same name or the same website counts as the same company. It is added once.
- Your list has one line for each person, with the same company on several lines? Only the first line is added.
- A company you deleted before doesn't come back. One marked **Do not contact** stays that way.
- If something goes wrong while saving a file, nothing of that file is saved.
- Everybody starts as **Lead**. Find them under **Never contacted** in [Companies](/companies).
