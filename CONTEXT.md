# CONTEXT — anticrm

Domain glossary. Use these terms in code, issues, tests and UI; avoid the synonyms listed under "Avoid". Italian terms used by the code and by the Italian UI are given in parentheses or in italics.

## Entities

### Company (Azienda)
A potential customer/partner organization. It carries the registry and verification data (company name, VAT number, website, city, revenue…) and the **Qualification**. It has zero or more Contacts. It corresponds to the "company" part of a row of the "All companies" sheet.
_Avoid_: "lead" as an entity name, "account", "prospect", "customer".

### Contact (Contatto)
_Deletion_: deleting a Contact or a Company cascades to the linked data (child Contacts, external keys, LinkedIn, Feed events, jobs, Proposals, shares, import/update rows); the Change history and the GDPR Suppression list entries remain.
A person working at a Company: name, role, email, phone, LinkedIn. It always belongs to exactly one Company. At most one Contact per Company is the **Main contact** (the file's "target contact"): the user chooses it; when missing, it automatically becomes the first Contact created, and "Find contacts" (*Trova referenti*) assigns it to the first in the ranking by Target roles. If one already exists and a better-priority one is found, "Find contacts" proposes replacing it (a Proposal on the `principale` field): the main contact never changes on its own. Choosing a main contact by hand closes the open Proposals for a different main contact. When a Contact becomes main without an email, "Guess email" (*Indovina email*) starts automatically; the Admin can turn this off. In Company lists, Views and Reports, the column **"Main contact generic email"** (Yes/No) says whether the main contact's email is a role mailbox (`info@`, `sales@`…), using the same list as the Contact's calculated field "Generic Email"; it is No if there is no main contact or no email. Likewise the column **"Main contact email matches name"** shows the main contact's "Email matches name" field (red on "Email does not match"); it follows the formula and colour of the Contact's field and is absent if that field is disabled or deleted.

The Main contact is the Company's reference person in company-level flows: it is the **target contact** of the "All companies" sheet published on SharePoint (name and email) and appears as derived columns in the Company list and queries (Main contact, its role, its email; plus number of contacts and presence of a contact with email).

Two distinct things derive from the Role: the general **role category** (CEO, Sales, IT…, read-only) and the **target role**, one of the Target roles categories that drive *Find contacts* (or none).
_Avoid_: "referente" as an entity name (used only to indicate the Main contact), "person", "lead".

### CRM key (`CrmKey`)
Readable identifier assigned by the CRM on creation: `A-000123` for Companies, `C-000123` for Contacts. Unique, immutable, never reused. It is the only key that is always present.

### VAT number (`PartitaIva`)
Of the Company, optional; if present it is unique. Always stored **normalized**: `IT` prefix, spaces and punctuation removed; if made only of digits and shorter than 11 characters, left-padded with zeros (Excel drops leading zeros). Values that are invalid after normalization are a validation error.

### External key type (Tipo chiave esterna)
Category of identifier coming from an external system (e.g. `reportaziende_url`, `dominio_sito`), with a normalization rule (`Text`, `Url`, `Domain`). Managed by the Admin.

### External key (Chiave esterna)
Pair (External key type, normalized value) attached to a Company. Unique per type: two Companies cannot share the same external key of the same type.

### Qualification (Qualifica)
Commercial status of the **Company** (e.g. *To be evaluated*, *Unlikely*, *Email draft created*, *Contacted by email*, *Already in touch*, *Not contactable*). Values are managed by the Admin in a lookup table. Qualification changes are tracked in the Change history like any other field.
When an **Outlook draft** is created (Graph answered OK) the Company moves from *To be evaluated* to *Email draft created*, only if it is still *To be evaluated*.
_Avoid_: "status", "stage", "phase".

### Company type (`TipoAzienda`)
Controlled commercial classification of the **Company**: *System Integrator*, *Software House*, *Consulting*, *Agency*, *Reseller*, *Customer*, *Other*. Empty for unclassified companies. It chooses which **Email template** to use. It is set by hand, from an import or with the enrichment "Classify company type", which never assigns *Customer* or *Other* and never overwrites an existing value.
_Avoid_: "category" (already the Contact's role category), "sector" (a distinct field).

### Personal email template
An email template belonging to **one user** (name, subject, HTML body, optional Company type, default, active, concurrency version). Selection considers only active templates: first the one for the requested Company type (the default, then the most recent), then the generic default. The body is saved and used 1:1; the placeholders `{{nome}}`, `{{cognome}}`, `{{azienda}}`, `{{email}}` are HTML-escaped.

### Outlook draft
A message created in the user's Outlook Drafts folder through Microsoft Graph, with template, personal signature and the suppression-list barrier. AntiCRM never sends: sending happens in Outlook. Each draft records an "Outlook draft" activity. Integration events are in the System logs (category `Office365`).
_Avoid_: "email sent", "sending".

### Suppression list (Lista di esclusione)
List of **Contacts** and **Companies** not to be contacted: people who asked not to be contacted any more, or customers, partners and competitors. The Contact level uses the email as key, the Company level the VAT number and applies to all its Contacts. For the reason *asked not to be contacted* only the hash of the key is stored. Entries are removed with a reason and never deleted; while active, the Admin can edit reason, notes, level and key (the edit stays in the system log). It combines with consents: a Contact's contactability is the result of both. The historical technical name `BlackList` remains only in API, DB and legacy code.

### Core field / Custom field
**Core**: typed field with its own column (e.g. `RagioneSociale`, `Citta`, `Email`). The Admin can change only its default value: label, type, options, validation and required flag are in the code. For additional constraints, Validation rules are used.
**Custom**: an additional field defined by the Admin for **one** record type only: Company, Contact or a Custom object. The same key can exist on several types as independent definitions. Stored in the `CustomFields` JSON column, searchable, filterable, exportable and versioned in the history like core fields.

### Developer Name
The stable **internal name** of a Custom object or of a field (custom, calculated, of an object, Relation): lowercase, digits and `_`, chosen at creation and **not editable**. It is what formulas (`[custom.dipendenti]`), import, History, Views and the API (JSON property `name`) use. It differs from the **label**, the text shown to the user, which can be changed at any time.
_Avoid_: "key" and "stable code" referring to an object or a field ("key" stays for External keys, the import matching key and the CRM key).

### Calculated field (Campo calcolato)
A **read-only** field whose value is an **Expression** (a subset of Excel syntax) evaluated on the values of other fields at read time, like a cell formula. E.g. `[fatturato] / [custom.dipendenti]`. Definable by the Admin or by the mapping step of an import when a sheet column is made of formulas. It appears in lists, filters, sorting, views and exports like a normal column; it is not written, not imported, not in the history and not in free-text search.
The field's **colour** can be limited to a single value ("Colour only the value"): so the Contact's system field "Email matches name" is red only when it is "Email does not match" (otherwise "Seems to match"; empty if email, first name or last name are missing). It compares the part before the @ with first.last, f.last, flast and the inverted forms, without accents or case (function `SLUG`).
The Contact's system field "Valid email" says "Yes"/"No" based only on the address **format** (one @, no spaces, a domain with a dot and a suffix of at least two characters); it ignores the outcome of email verification and is "No" if the email is missing.
The Contact's system fields **"No. of excluded emails"** and **"Excluded emails"** count and list the addresses excluded from future proposals ("Exclude email" button or automatic exclusion of the generic one), without duplicates by case: they are the same emails the record page shows under the email. They serve Reports, Views and filters (e.g. "No. of excluded emails > 0"), follow the visibility of the Email field and do not appear among the record page's calculated fields.

The Contact's system field **"Company qualification"** is the Qualification of the Contact's Company, read-only: in Contact Reports it is used without adding the Company relation, in the list it is a default column and in the record page it appears among the fields. It follows the visibility of the Company's Qualification field; it is edited on the Company record or with the Contact bulk update, which writes it on the linked Company (Company permissions and rules; several Contacts of the same Company change it once only, and "Restore" brings it back to the previous value).
_Avoid_: "formula field" (use Calculated field), "derived field", "virtual field".

### Marketing status (Stato marketing)
A system calculated field (Privacy group, Admin only) telling whether a Contact or a Company can receive commercial communications. For a Contact it is `valid consent`, `no consent` or `excluded`; for a Company `contactable` or `do not contact`. It is not stored: it derives from the current exclusions and consents. The rules are in the user guide, section "Stato marketing".
`marketingStatoCompleto` is the system calculated field that explains the cause of the result (missing email, invalid consent or exclusion), including the Contacts involved for a Company.
_Avoid_: "consent status" (consent is the datum; Marketing status is the result calculated on it).

### Odoo block
A **read-only** block in the company page that shows the partner of an Odoo instance found by **VAT number**, with a link to its record in Odoo. It is not a stored field: the data is read live with the credentials of the user looking at it. The `res.partner` fields to show are configurable; "Account type" derives Customer or Supplier.
_Avoid_: "Odoo field", "Odoo sync" (nothing is copied into AntiCRM).

### Odoo credentials
A user's personal **Odoo login** (which may differ from the AntiCRM email) and **API key**, with which AntiCRM queries Odoo on their behalf: they see only what the user can see in Odoo. The key is encrypted with Data Protection and never comes back in clear from the APIs.
_Avoid_: "Odoo password" (the password is never needed), "token".

### Custom object / Relation field
The **Custom object** is a type created by the Admin, with a definition of scalar fields and records in the shared table `RecordOggetto`. Company and Contact remain typed core entities. A **Relation field** is a lookup configured on the source object (also Company or Contact), with a typed N:1 target and an automatic inverse list on the target. Relation values are links with FK, not IDs in the custom record JSON.

### Danger Zone
The set of whole-database operations reserved to the Admin: **Backup** (a consistent, downloadable copy), **Restore** (go back to a database present in the data folder) and **Reset** (delete the data leaving users and configuration). Each asks for a written confirmation and leaves a safety backup.
_Avoid_: "reset" alone, "database cleanup", "wipe".

## Audit

### Audit fields
Present on every record: **Created at** (`CreatedAt`), **Created by** (`CreatedBy`), **Updated at** (`UpdatedAt`), **Updated by** (`UpdatedBy`). Dates in UTC, shown in Italian time. Filled only by the system.

### Change history (`StoricoModifica`)
Log of every field change: entity, record id, operation (insert/update/delete), field, **old value**, **new value**, user, date, and any import Batch that caused it. Relation-field changes are recorded on the source record (`relazione.<key>`) and on the linked/unlinked ones (`relazione-inversa.<key>`), with name and ID captured at the time of the change. Not editable, not even by the Admin.

## Lists, search, views

### Query (`EntityQuery`)
Complete description of a list of Companies, Contacts or records of a Custom object: free-text search, filters, sorting, visible columns, pagination. It is the same structure used by lists and Export; saved Views also cover the lists of custom records.

### Filter
A condition `{field, operator, value}` on a core, custom or audit field or (for the Contact list) of the linked Company. Several filters combine with AND.

### View (Vista)
A Query saved with a name by a user, for the Company list, the Contact list or a single Custom object type. Personal by default; it can be **shared** (visible read-only to other users). Custom views cannot be used for scheduled Jobs on Companies and Contacts.

### Export
A CSV or XLSX file with **all** rows of a Query (not only the visible page) and only the visible columns; also available on Custom object lists.

### Report
A saved definition distinct from the View: it starts from a Company, a Contact or a Custom object and follows up to two relations (three instances overall), with columns, filters and sorting. The detail report allows only one inverse 1:N expansion; the preview is paginated and the export is CSV, XLSX or PDF with format-specific limits. Reports are personal or shared read-only. In the viewer the headers sort the results, on the server and only for reports without grouping or measures; column order is chosen in the designer. A report with grouping or measures can have **measure conditions** (HAVING, in AND, up to 6, operators `eq`/`neq`/`gt`/`gte`/`lt`/`lte` with a numeric value): they keep only the groups that satisfy them, e.g. "Count > 1" to find duplicate Contacts by grouping Company, First name and Last name.

### Quick queries (Querypad)
**Admin** tool to write SQLite SELECTs on physical tables and view the results. It does not use the Report definition nor the three-instance limit; the read-only connection prevents accidental changes.

## Bulk updates

**Bulk update**: an `UPDATE … WHERE`-like operation on a selection of records. A filter is chosen, and one or more fields are assigned with a constant, a copy of a field or a formula. It always goes through a persisted **preview**, then is applied or cancelled; after applying it can be restored.

## Import

### Matching key
The key the user chooses to decide whether a file row matches an existing Company: `CrmKey`, `PartitaIva` or an `ExternalKey` of a specific type. The row's Contact is then matched **within the Company found** (Contact CrmKey, then email, then name).

### Import batch
One execution of the import: file, sheet, mapping, matching key, mode, counts and outcome per row. It always starts with a **dry-run** and is **applied** only after confirmation. Applied changes appear in the Change history with a reference to the batch.

### Import modes
- **Insert only**: creates new Companies/Contacts; rows matching existing records are skipped.
- **Update only**: updates existing records; rows without a match are skipped.
- **Upsert**: updates if there is a match, otherwise creates.

### Mapping template
A saved association between a file's column headers and CRM fields (Company, Contact, external keys), reusable for later imports of the same format.

## Enrichment

### Enrichment type
An automatic operation on a Contact or a Company: `linkedin.cerca-contatto`, `linkedin.importa-profilo`, `linkedin.verifica-impiego`, `email.indovina`, `email.verifica`, `azienda.verifica-sito`, `azienda.trova-linkedin`, `azienda.trova-referenti`, `azienda.trova-referenti-leggero`, `azienda.profilo`, `azienda.classifica-tipo`, `azienda.crea-bozza-outlook`. The roles that "Find contacts" considers are the **Role order** (see below).

The **Company's initial search** requires the Qualification "To be evaluated" when the individual Job item runs. The explicit list is: `azienda.verifica-sito`, `azienda.trova-linkedin`, `azienda.trova-sito-da-linkedin`, `azienda.trova-referenti`, `azienda.trova-referenti-leggero`, `azienda.email-personale`, `azienda.profilo`, `azienda.sito-e-contatto-reportaziende`. If the Qualification changed, the item is skipped with the reason visible in the Job; in a mixed selection the other Companies proceed. Contact enrichments, assignment or re-evaluation of the Main contact, Company type classification and Outlook flows do not apply this requirement.

**"Find contacts Light"** searches for at most 3 people among the Target roles, spending very few requests of the cookie: first the web search, then at most one targeted LinkedIn search and one page of the generic one, and it reads the profile only of the candidates to import that the headline does not confirm (at most 3). It does not check position changes of contacts already present. It can be scheduled and respects the LinkedIn hourly cap. "Find contacts" remains for importing employees up to the per-Company limit.

Enrichments are support tools, not a guarantee of accuracy. Quality depends on external sources: many companies maintain their online presence poorly or update it rarely, so search can also return inaccurate data. The **confidence** guides review but does not replace checking sources and evidence.

### LinkedIn link
A confirmed association between a Contact and their LinkedIn profile (normalized URL + profile identifier). Without a link, neither profile import nor employment check is done.

### Employment check
Check that the current experience declared on the LinkedIn profile is at the CRM's Company. Outcomes: **Confirmed**, **Changed** (the Contact works elsewhere; the new declared company is recorded), **Uncertain**.

### Job / Job item
A **Job** is an execution of an Enrichment type on one or more records; each record is a **Job item**. A Job is *single* (one item, launched from the detail) or *bulk* (from a selection, Query or View). Jobs run in the background and can be **paused** (e.g. LinkedIn block). Each Job item has an **explicit outcome** (Processed, No change, Missing prerequisite, Not found, To confirm, Different data, Source unreachable, Resource blocked, Error…): the job page shows the counts and lets you filter the records, to recognise recurring difficulties.

### Proposal (Proposta)
Result of an enrichment that would change a field: current value → proposed value, **confidence** 0–100, evidence. It is **applied** automatically if the confidence exceeds the threshold of its type, otherwise it stays **pending** acceptance or rejection by a user.
Rejections stay in the record's Proposal history: proposing the same field and value again reduces the new confidence by **60% relative** (90 → 36), with the reason in the evidence, and still requires a new manual acceptance. The penalty is not cumulative and applies also across different enrichments and after the job is deleted; it does not affect other records, fields or values.
_Avoid_: "suggestion", "patch".

### Role order (Target roles)
The order of the **commercial role categories** that "Find contacts" uses to prioritise contacts. The Admin changes it from the page *Administration › Roles* (dragging rows or with the arrows) and it applies to the whole installation. Each Contact has the **target role** derived from its Role (the first matching category, in code order, stored by name); its **priority** is the position of the category in this order, computed at read time: reordering changes the ranking immediately without rewriting Contacts. The code order is the one carried by `roles.json` and remains the default.

### Schedule (Pianificazione)
A rule that periodically launches an Enrichment type on the records of a View (e.g. employment check every 90 days). Not all types can be scheduled: "Create Outlook drafts" requires choosing templates and is launched only from its dialog.

### Automatic job
A Job created by the system (`UtenteId = system`) from a save, without the user launching it: "Guess email" on the Main contact without email and "Classify company type" on the Company without a Type. One job per save, deduplicated against items already queued, with a re-check at execution and an Admin switch.

## Settings

### Application settings
The items changed during use — language model (provider, keys and models), web search (SearXNG) and email (Resend key, sender) — live in the database and are edited from *Settings › Language model*, *Web search* and *Email* (Admin only), with environment variables as the starting point. Start-up settings stay in the environment (database path, Data Protection keys, public URL, first administrator, import file limit).

### Public site
The part of anticrm visible without an account, at `/`: landing page, privacy notice and, in future, features, feedback and blog. It is static (Astro, `src/AntiCrm.Site`) and separate from the **app** (`/app`) and the API (`/api`). _Avoid_: "app homepage" (the app's Home is `/app/`), "landing" to mean the whole site.

### Beta subscriber
A person who left name and email in the public site's form, with the consent given at that moment (date and version of the notice recorded). Not an app user nor a Contact: the list is in Setup › Beta subscribers and is deleted on request. _Avoid_: "lead" and "user" for these records.

### LinkedIn session
The `li_at` cookie with which LinkedIn enrichments run. It is **personal per user** (*Settings › LinkedIn*, stored encrypted); there is no shared fallback and every user, administrator included, must set their own. The page *Settings › Diagnostics* shows which personal cookie is in use and tests it. Each account works on its own: one request at a time and one item at a time per cookie, but different accounts in parallel; a block or an expired cookie pauses only that user's jobs. If LinkedIn rotates the `li_at` during use, the new value is saved encrypted at the end of the item and the page shows when it was updated.

### Pause after a LinkedIn block
When LinkedIn limits an account (HTTP 429, 999, 403), that user's LinkedIn jobs pause for a time that grows with close-together blocks: 30 minutes, 2 hours, 8 hours, then 24 hours; after 48 hours without blocks it starts again from 30 minutes. At the end of the pause the jobs resume on their own; during the pause they cannot be resumed or started. An expired cookie is not a block: jobs stay stopped until the user updates the cookie.

### LinkedIn budget
The daily cap (UTC day) of each LinkedIn account: items started, searches and profiles read, in *Setup › Enrichments*. It is checked when each item starts; when the cap is reached that user's jobs pause and resume on their own when the budget is back.
Next to it is the **hourly cap** (UTC hour) of searches and profiles: an item starts only if it fits, and an enrichment that declares its maximum cost ("Find contacts Light") starts only if the cost fits in the remainder of the hour. When the cap is reached only that job pauses and resumes on its own the next hour; starting a job is not refused. Reads served by the LinkedIn cache (saved responses, from 2 days for a profile to 90 for a company's identity) and searches done with web engines do not consume budget.

### Language and translation

The **language** is a user preference for the interface: **Automatic** follows the browser language; Italian and English are available and other locales may follow. Labels, messages and accessibility texts of the UI are translated, not the data of Companies, Contacts or Custom objects, nor routes and Developer Names. **Translation** overrides are managed by the Admin in Setup and use stable keys.

_Avoid_: translating `companies`, `contacts`, the technical API names or user-entered values.

## User roles

- **Admin**: everything, plus management of users, Qualifications, External key types, Custom fields, Custom objects and Relations, Calculated fields, Quick queries, **Translations**, auto-apply thresholds, Schedules, role order, **Import**, application settings (model, web search, email).
- **User**: views and edits Companies, Contacts and custom records, fills Relation fields, uses and saves Reports, changes Qualification, exports, manages their own Views, views the History, launches enrichments, accepts or rejects Proposals. Does not see the Administration areas (Import included): access is denied on the API side too.

## Permissions and sharing

### Owner (Proprietario)
The user who owns a Company or a custom-object record: sees and edits the record. Whoever creates a record becomes its owner. If creation does not come from a user (job, import, enrichment) the owner is the first Admin by creation date. There are no records without an owner. Contacts have no owner: they follow the Company.
_Avoid_: "assignee", "owner" as a UI name.

### Share (Condivisione)
Grant of a record to a user, or to "All users", with **Read** or **Edit** right. A record shared as read-only can be seen but not edited (403).
_Avoid_: generic "permission", "access" without the right.

### All users
A special share recipient: every user, including future ones, inherits it. Records that had no real owner at migration were assigned to it with edit rights.

### Always share
A personal setting: records created by the user are born shared with a default list. It does not change existing records.

### API key
Credential for an external service, tied to a user: it acts with their visibility and permissions, on `/api/v1`. The full token is shown only once. It can be read-only or disabled.
_Avoid_: generic "token", "API key" in the interface.

### Company feed
Persistent list of events detected on employments and Companies, with filters, pagination and turnover statistics. The Feed applies the same visibility as Company records, except the completed-job summaries, which do not concern a Company; it is not a technical log and does not replace the History.
_Avoid_: "global timeline" when the Feed filtered by visible records is meant.

### Recent view
A system view that orders the records the user opened or edited recently. It records navigation without creating a change in the History.

### Relation field
A field of a Custom object that links a record to a Company, a Contact or another Custom object. The relation is N:1, shows the linked record and makes the paginated inverse list available.

### Validation rule
A constraint applied by the server to the fields and actions of a record type. A rule can block creation or update with an error tied to the field; it is not a mere visual hint in the form.

### Job engine
The background worker that runs Jobs and Job items. It has an operational state observable in Diagnostics and monitored by the System log: started, stopped, queue stuck, items blocked or resumed.
