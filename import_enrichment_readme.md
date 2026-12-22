# Importing enrichment caches into AntiCrm

`tools/import_enrichment.py` imports into AntiCrm the data collected by `enrich.py` in the project's `cache*` folders:

```text
/path/to/lead-list-enrichment
```

The script uses AntiCrm's authenticated HTTP API instead of the SQLite database, so validations, permissions, foreign keys, audit and change history are preserved.

## Import rules

The import is conservative:

- Companies are matched mainly by VAT number (Partita IVA);
- if the VAT number is not available, the company name is used only when the match is unique;
- AntiCrm fields that already have a value are never overwritten;
- cache values are added only to empty fields;
- Contacts are matched by LinkedIn, email or normalized name;
- `people` profiles are all imported by default;
- unverified websites, invalid VAT numbers and ambiguous matches are reported and not imported automatically.

## Prerequisites

```bash
python3 -m pip install requests openpyxl
```

You need an AntiCrm user with the `Admin` role.

Supported variables:

```bash
export ANTICRM_URL=http://localhost:5080
export ANTICRM_EMAIL=admin@example.com
export ANTICRM_PASSWORD='...'
```

`ADMIN_EMAIL` and `ADMIN_PASSWORD` are also accepted.

## Preview, no writes

The default mode does not modify AntiCrm and only generates the Excel report:

```bash
python3 tools/import_enrichment.py \
  --source-dir /path/to/lead-list-enrichment \
  --report /tmp/anticrm-enrichment.xlsx
```

If `--source-dir` is not given, the script looks for a `lead-list-enrichment` folder next to the AntiCrm repository.

If `--report` is not given, the default report is created at:

```text
out/anticrm-enrichment-YYYYMMDD-HHMMSS.xlsx
```

The `out/` folder is excluded from version control because the reports contain personal and commercial data.

## Applying the changes

After checking the Excel sheet:

```bash
python3 tools/import_enrichment.py \
  --source-dir /path/to/lead-list-enrichment \
  --report /tmp/anticrm-enrichment.xlsx \
  --apply
```

With `--apply`:

1. the current state of AntiCrm is read again;
2. the plan is regenerated so that values entered after the preview are not overwritten;
3. Companies are imported through AntiCrm's API import wizard;
4. Contacts are created or updated through the CRUD API;
5. a final report with the outcome of each operation is written.

## Useful options

| Option | Description |
|---|---|
| `--target-only` | Import only the target contact, excluding the full `people` list. |
| `--existing-only` | Update only Companies that already exist; ignore new Companies and their Contacts. Mutually exclusive with `--new-only`. |
| `--new-only` | Add only Companies with no VAT match; ignore existing Companies. Contacts are considered only for new Companies. |
| `--piva PIVA` | Limit processing to one VAT number; can be repeated. |
| `--max-companies N` | Limit the number of Companies, useful for a trial run. |
| `--max-contacts N` | Limit the number of planned Contacts. |
| `--contact-offset N` | Skip the first N planned Contacts, useful to resume an import in batches. |
| `--include-unverified-site` | Also include unverified websites; use only after a manual check. |
| `--continue-on-import-errors` | Apply the valid rows even if the batch preview contains errors. Use with care. |
| `--url URL` | Overrides `ANTICRM_URL`. |
| `--email EMAIL` | Overrides the user read from the environment. |
| `--password PASSWORD` | Overrides the password; prefer an environment variable. |

Preview of existing Companies only:

```bash
python3 tools/import_enrichment.py \
  --existing-only \
  --report /tmp/anticrm-existing-only-preview.xlsx
```

Limited trial run:

```bash
python3 tools/import_enrichment.py \
  --max-companies 10 \
  --max-contacts 20 \
  --target-only \
  --report /tmp/anticrm-enrichment-test.xlsx
```

## Excel sheets produced

- **Summary**: counts, mode, source and results of the operation.
- **Differences**: field, AntiCrm value, cache value and planned action.
- **Companies**: status of each Company, match found and fields that can be added.
- **Contacts**: status of each Contact, match found and fields that can be added.
- **Source conflicts**: different values collected from different caches for the same entity.
- **Errors**: API errors, write errors and operational problems.

Rows with the action `not modified: value already present in AntiCrm` are informational differences: the existing value is kept.

## Fields handled

For Companies, when present and available in the AntiCrm catalog:

- VAT number and company name;
- revenue, website, phone, city and province;
- company LinkedIn page, confidence, main source and notes;
- enrichment custom fields, including service description, data/database skills, partnerships, group, employees, sources and candidate websites;
- foreign keys `reportaziende_url` and `dominio_sito`.

For Contacts:

- name, role, email, email type, phone, LinkedIn and notes.

## Operational safety

- Do not use `--apply` before checking the preview.
- Avoid typing real passwords directly in the shell when an environment variable can be used.
- The report may contain emails, phone numbers, LinkedIn URLs and commercial information: keep it outside the repository.
- An error in the batch preview blocks the apply step, unless `--continue-on-import-errors` is used explicitly.
- Invalid VAT numbers and ambiguous matches stay in the report for analysis, but never automatically create duplicate Companies.
