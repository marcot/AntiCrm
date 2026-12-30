# AntiCRM — user guide

> The same guide is published inside the app, under **Help › Feature guide**. Terms (Company, Contact, Qualification, Proposal, View…) are those of the glossary in [`CONTEXT.md`](../CONTEXT.md). For installation and an overview see the [README](../README.md). The interface is localized in Italian and English; labels below use the English interface names.

## Feature guide

User manual of the interface.

**Index** — [What it is for](#what-it-is-for-and-where-it-excels) · [AI assistant](#ai-assistant) · [Leads and Opportunities](#leads-and-opportunities) · [Bulk update](#bulk-update) · [GDPR consents](#gdpr-consents) · [Suppression list](#suppression-list) · [Sign-in](#sign-in-and-password) · [Language](#language) · [Users](#users) · [System log](#system-log) · [Home](#home) · [Dashboard](#dashboard) · [Reports](#reports) · [Recently visited pages](#recently-visited-pages) · [Company and Contact lists](#company-and-contact-lists) · [Saved views](#saved-views) · [Export](#export) · [Record page](#record-page) · [Outlook email](#email-in-outlook-drafts-and-direct-sending) · [Email templates](#personal-email-templates-and-company-type) · [Import](#import) · [Qualifications, fields and keys](#qualifications-custom-fields-calculated-fields-and-external-keys) · [Enrichment](#enrichment) · [Thresholds](#auto-apply-thresholds) · [Proposals](#proposals) · [Activities](#activities) · [Enrichment administration](#administration--enrichment) · [Settings](#settings) · [Roles](#roles-and-permissions)

### What it is for and where it excels

anticrm is an **operational CRM for commercial prospecting**: it manages Companies and Contacts coming from extractions (reportaziende.it) and from Excel or CSV files, and completes them with **automatic enrichment** (website, LinkedIn page, contacts, email, company profile, Company type). The goal is that whoever works on the lists can find, understand, update and contact records quickly, **without losing traceability or control** over automatic changes: data completes itself, but every change stays verifiable.

| Where | What it excels at |
|---|---|
| **Companies and Contacts** | Dense lists with full-text search, filters and saved views (own, shared, recent); bulk update from a filter with preview, apply and undo; CSV/XLSX export; calculated columns (for example "Main contact generic email") that make gaps in the data visible. |
| **Record page** | Everything about a record: fields, linked contacts, change history field by field, pending proposals, consents and excluded emails. |
| **Enrichment, Jobs and Proposals** | The strong point: asynchronous, schedulable jobs that produce **proposals with a confidence level**. Above the threshold they apply themselves, below it they wait for your decision; a rejected value is not proposed again. |
| **Reports** | Multi-object designer with groupings, measures and filters described in words; export, duplication and conversion into a view of the main object. |
| **Dashboard and Home** | Components that aggregate fields (sums, averages, counts) with charts and grids; the Home is configurable. |
| **Feed** | Tracks job changes on LinkedIn and turnover in the companies you follow. |
| **Suppression list and Consents** | Granular, versioned and revocable GDPR exclusions and consents: a blocked contact is neither enriched nor contacted. |
| **Import** | Matching on a key of your choice, handling of conflicts and warnings. |
| **Setup (Admin)** | Custom objects, fields and formulas, validation rules, roles and per-record permissions, API keys for integrations, backup and restore, translations, links with Outlook, SharePoint and Odoo. |

Compared with a generic CRM, anticrm is stronger on three things: **trust in automatic data** (proposals, thresholds, history), **no-code flexibility** (objects, fields, formulas, reports and views) and **daily use** (dense grids, WCAG 2.2 AA accessibility, Italian and English, light and dark theme, keyboard navigation).

### AI assistant

The **assistant** (icon at the top, *AntiCRM Assistant*) works only on AntiCRM data and functions, with the permissions and visibility of the user using it. It can:

- **Query data**: search companies and contacts, count the records that satisfy filters, or list, rank and aggregate (sums, averages, grouped counts) with the same power as a report, without saving anything. Only the user sees the tables.
- **List metadata**: the fields of Companies, Contacts and custom objects with type and operators, the **values of a list** (for example Qualification or Company type) and custom objects with their relations. The assistant also uses them to write correct filters.
- **Look up jobs**: given the ID, it shows the status and progress of a job; without an ID it lists jobs, also filtered by status (active, finished, failed…) or type, newest first. Only ID, type, status, counts and dates reach the model, not the description. The Admin can look up all of them; other users see their own and the LinkedIn tracking jobs.
- **Propose**: a **report**, a (private) **view** of Companies, Contacts or a custom object, a dashboard, an email draft, a calculated field (Admin only), a bulk update or the **edit of a single record** (for example "add Hello to Mario Rossi's notes": set, append or clear a field of a company or a contact, up to 5 fields). The assistant finds the record by name among those you can see; if it finds more than one it asks you to be more specific, and the preview, the edit permissions and the undo are those of the bulk update. Nothing changes until you press *Confirm*; proposals expire after 15 minutes, and reports, views and dashboards are always created private.
- **Advise**: explain, step by step in the interface (menus and Setup pages), how to achieve a result with AntiCRM's tools. It does not write code, SQL or scripts and does not promise functions AntiCRM does not have.

Limits: 200 requests per day per user, history reduced to the latest requests, one request can consult supporting data at most three times. The text of the request, the metadata and the summary of the jobs consulted go to the model provider configured in *Setup › AI model*.

#### Assistant on WhatsApp

If the administrator has enabled the service's WhatsApp number, open **User settings › WhatsApp**, generate a code and send it from your personal number to the service number. The code is valid for a single link and expires; you can revoke the number from the same page. Every message sent from that number uses your AntiCrm permissions. An unlinked number cannot read CRM data.

To confirm a proposal in chat, set a PIN on the WhatsApp page and follow the instructions in the assistant's reply. The PIN typed on WhatsApp may stay in your phone's history; do not share it. Proposals expire after 15 minutes and permissions are re-checked when you confirm. If you lose your phone or no longer want to use the channel, revoke the link in AntiCrm right away.

**Administrators:** the QR code in **Setup › WhatsApp** links the service's dedicated number; there is a single number for the whole installation and it is managed only there. On the phone of that number, open **WhatsApp › Settings › Linked devices › Link a device** and scan the QR code. This uses Baileys, an unofficial integration that can disconnect or be limited by WhatsApp. The service number is distinct from the personal numbers users authorize later.

### Leads and Opportunities

- Leads can be created by the authenticated API or by a public web form configured by the Admin. Forms have a slug, a mapping to Lead/Contact, required fields, purposes and an HTML/CSS template without arbitrary JavaScript.
- In a form's HTML the fields are named after the field key; each consent is a checkbox named `consenso.<purpose code>`. The purposes in `finalitaObbligatorie` must be ticked. After submission the visitor sees the page `/moduli-web/<slug>/inviato`.
- A Lead can be qualified, evaluated with weighted scoring rules and compared with existing Companies/Contacts. Matching produces suggestions: conversion requires confirmation.
- Conversion creates or reuses a Company, creates or reuses a Contact and creates an Opportunity in a configurable pipeline. The operation is atomic and idempotent.

### Bulk update

- From the lists of Companies, Contacts, custom objects, Leads and Opportunities you select rows and open **Bulk update**. In custom objects you can also select all the query results.
- For each field you choose a value: a fixed text, a copy of another field of the record, or a formula, for example `UPPER([ragioneSociale])`. Fields in square brackets are the record's fields.
- Before applying you see the **preview**: for each record the outcome (to change, unchanged, skipped, conflict, error) and the change field by field. No data changes until you apply.
- A record modified by others after the preview is not overwritten: it appears as a conflict. A record that cannot be modified stays skipped. An invalid value blocks only that record.
- Applying writes in blocks of 200 records, letting other users and the worker through. If it is interrupted (for example by a server restart) the records not yet written are shown as errors and those written can be restored.
- After applying, the batch can be **restored**: each field goes back to its previous value, except those changed in the meantime. The changes stay in the history with origin "Bulk".
- The dialog lists recent batches. Each user sees their own; the Admin sees all.
- On Leads and Opportunities you cannot bulk-change the Opportunity stage or the Lead status.

### GDPR consents

- Purposes are independent and configurable with legal basis, whether mandatory, retention days and double opt-in. Each consent keeps purpose, privacy-notice version, timestamp, source, form and technical evidence.
- Double opt-in sends an email link valid for 48 hours; the consent stays pending until confirmed. Scheduled retention (or started from *Administration › Retention*) anonymizes expired Leads and evidence, keeping the minimum technical audit needed.
- Revocation is possible through a personal token or from the administration area. Tokens are stored only as hashes and expire.
- The Admin can handle requests of access, rectification, erasure, restriction, objection and portability. Texts and legal bases must be validated by the data controller or the DPO/consultant.

- The links in confirmation and revocation emails open a page with a button: the click confirms or revokes; merely opening the link does not.
- Revoking a consent (from the link or from the Admin) puts the contact in the Suppression list as an opt-out. It is removed only if the person confirms a new consent from the opt-in link, or if an Admin removes the entry.
- From the site, the data subject can send a request (access, rectification, erasure, objection…) through the form linked in the privacy notice. Objection and erasure requests, once handled, put the contact in the Suppression list.
- An erasure on request, from the Contact page, removes email and phone and leaves the record with the date of erasure. The record stays in the CRM as a "do not contact again" trace; the page banner reminds you.
- In web forms the consent block is generated from the form's purposes: boxes are not pre-ticked and carry the link to the privacy notice. If the form has no notice or no purposes, the list and the editor show a warning; publishing asks for confirmation but is not blocked.

### Suppression list

- List of subjects not to be contacted, at two levels: **Contact** (email key) and **Company** (VAT-number key, applies to all its Contacts).
- From a Contact's or Company's page you add an entry with reason (customer, partner, competitor, other) and notes. The page shows a banner with the reasons that prevent contact, whether the Suppression list or a consent.
- Authenticated users see the entries in their own scope; the Admin also sees the full keys, imports from CSV and can remove an opt-out. Every removal requires a reason and leaves the entry in the history.
- The **Export Excel** button downloads a real `.xlsx` file with the currently loaded rows, keeping keys and VAT numbers as text.
- From the Suppression list the Admin can also import a CSV of emails only, one per line: emails present in Contacts are emptied and recorded as excluded, so enrichment does not propose them again; those without a match stay in the import summary.
- In the **Excluded emails** tab, visible only to Admins, there is the paginated global list of all manually excluded emails, with quick search, Contact, Company, date and the user who decided the exclusion. From each row the Admin can remove the exclusion; the email is not automatically restored in the Contact.
- Opt-out entries do not keep the email in clear, only a hash with a secret (`ANTICRM_BLACKLIST_KEY`).
- Contactability is also shown in the Contact and Company lists, in the "Contactability" column: it shows `OK` or `NO` with the reason. You cannot filter or sort on that column.
- In the list, the **name of the linked record** and the **key** of each entry are links to the Contact's or Company's page (they stay text if the entry has no linked record or the user cannot see it).
- **An excluded Company blocks its Contacts**: Outlook drafts, commercial emails and the assistant do not go to a contact of an excluded company, even if its email is not listed on its own. The **Company** page shows the banner with its reasons and, if only some people are excluded, a warning "N of M contacts not contactable" with name, reason and a link to each.
- **Enrichment uses the same logic** for Contacts and Companies: an excluded Company or Contact comes out as *skipped* ("Company blocked", "Contact blocked") and is neither searched nor enriched.
- Also blocked are enrichment (the Contact comes out as skipped), import (a Company in the Suppression list is not imported), commercial emails and the SharePoint sheet, where the blocked Main contact comes out without email and phone.

#### Marketing status

A **read-only** calculated field that says whether a record can receive commercial communications. It has no stored value: it is computed at every read from the current exclusions and consents, so it changes immediately when a consent or an exclusion changes. It is visible only to the Admin, like the other privacy fields. The Admin can place it in the record page layout, where it appears as a calculated value.

**Contact.** Three values, evaluated in this order:

| Value | When |
|---|---|
| `escluso` (excluded) | there is an active exclusion: business on the Contact (by id or email) or on its Company (by id or VAT number), or an active, non-expired GDPR exclusion on the Contact or the Company. |
| `senza consenso` (no consent) | the Contact has no email, or there is no valid marketing consent for its email. |
| `consenso valido` (valid consent) | all other cases. |

A marketing consent is valid if the last choice recorded for that email is granted, not revoked, not anonymized and, when double opt-in is required, verified. Between two choices at the same instant the one with the higher id wins.

**Company.** Two values:

| Value | When |
|---|---|
| `da non contattare` (do not contact) | the Company has an active business or GDPR exclusion (by id or VAT number), or at least one of its Contacts is `senza consenso` or `escluso`. |
| `contattabile` (contactable) | all other cases. |

Consequence to keep in mind: a single Contact without email or consent is enough for the whole Company to become `da non contattare`. This is the current rule; if it does not match what you need, it must be revisited in the field definition.

Related fields, with the same visibility: `marketingConsenso` (yes/no), `marketingEsclusione` (yes/no), `marketingUltimaScelta` (`concesso`, `revocato`, `in attesa verifica`, `negato`) and `marketingUltimaSceltaIl` (date of the last choice). `marketingStatoCompleto` ("Full Marketing Status") summarizes the cause, including the Contacts involved when the block comes from the Company.

#### Marketing privacy reports

At start-up the Admin finds three ready-made personal reports in **Reports**:

- **Privacy · Marketing · Contacts without consent**: the last marketing choice is not a verified positive consent;
- **Privacy · Marketing · Excluded contacts**: active business or GDPR exclusion, with type, reason, origin, date and expiry;
- **Privacy · Marketing · Companies not to contact**: the company's exclusion, or at least one contact without consent or excluded.

The privacy detail fields are available only to the Admin and can also be used for preview and CSV/XLSX/PDF export. A GDPR projection not linked to a record is deliberately left out of the report: it keeps only an HMAC and cannot be traced to a Contact or a Company.

The technical path remains `/black-list` for compatibility with existing clients; the name shown in the interface is **Suppression list** (Italian: *Lista di esclusione*).

### Sign-in and password

- Sign in with email and password; select **Remember me on this device** to keep the session after closing the browser, with a sliding expiry of **14 days**. The option is off by default: without it the cookie is a session cookie and expires anyway after 8 hours of inactivity. After **5 failed attempts** the account is locked for 15 minutes (the Admin sees "Locked until …" in *Administration › Users*).
- **Forgot password**: enter the email and a link valid for **one hour** arrives; the reset page asks for the new password (at least 12 characters). The response shown is identical whether the address exists or not, so it is not possible to discover which emails are registered.
- Without `RESEND_API_KEY` emails are not sent: they end up in the application log (useful in development).
- The **first administrator** is created at start-up from `ADMIN_EMAIL`/`ADMIN_PASSWORD`, only if no Admin exists yet.
- **Personal password change**: *Settings › Change password*, requires the current password.
- Successful, denied or locked sign-ins, reset requests and password changes are recorded with user, date/time and IP origin in the **System log**.

### Language

The interface starts in **Automatic**: it uses the browser language, with Italian and English available. Each user can fix their own choice from *Setup › Settings › Appearance › Language*; the preference is saved in the profile and applies on all devices. **Automatic** goes back to following the browser.

The Admin can edit labels from *Setup › Administration › Translations*: search a key, select the locale, save the override and use **Restore default** to remove it. To add a language enter its code (for example `fr`) and save at least one key; the locale will then appear in the selector. Routes (`/companies`, `/contacts`, `/objects/...`), technical names and Company/Contact data are not translated.

### Users

Admin only (*Administration › Users*).

- **New user**: email, name and role (Administrator or User). They receive an email with the link to set the password.
- **Edit**: name, role, active account. Deactivating a user immediately invalidates their open sessions. **At least one active administrator** must remain: the last one cannot be demoted or deactivated.
- **Resend invitation / Send password reset**: resends the password-setting email.
- States visible in the list: Active, Invitation pending, Deactivated, Locked until…

### System log

Admin only (*Administration › System log*). The log collects:

- security events: successful, denied or locked sign-ins, password reset requests, resets and password changes, sign-outs and rate-limit rejections;
- application errors of level `Error`/`Fatal` produced through `ILogger`/Serilog, including unhandled exceptions, email-sending errors, and worker and scheduler errors.

Authentication and password events have searchable codes such as `auth.login.riuscito`, `auth.login.fallito`, `auth.login.bloccato`, `auth.password.reset-riuscito` and `auth.password.cambio-fallito`. Each row includes, when available, date/time, category, message, user/email, IP address and origin chain, HTTP method, path and trace ID.

The list is searchable by text, filterable by date-and-time range and level, sortable by date, level, event, user or IP address. Technical details are collapsed by default. The log is not an audit of every navigation or of every `4xx` response: warnings and normal information stay in the application's technical log. Passwords, reset tokens, request bodies and email content are not stored.

### Home

The start page (the **Home** entry in the left menu) summarizes the situation: Companies, Contacts (with the share that has an email), Verified emails, Proposals to review (with the activities in progress). Below:

- **Companies by qualification**: clicking a qualification opens the Company list already filtered.
- **Activity**: changes of the last 7 days, contacts linked to LinkedIn and — if any — contacts who no longer work at the company, with a link to the filtered list.
- **Latest imports**, with new/updated counts and a link to the batch.

### Dashboard

**Dashboards** show **aggregated** data — sums, averages, counts — in grids and charts. They differ from Reports (which extract detail rows) and from Views (which save a filtered list): here totals are computed, optionally grouped. You find them in the left menu, in the **Reports** section (after "Objects"), under **Dashboard** (right after "Reports"). The **original Home** you see on the home page is itself a Dashboard, a system, read-only one: to customize it you duplicate it (see "Changing the home page").

#### Creating a dashboard

1. Open **Dashboard** in the menu and press **New dashboard**.
2. Write the **Name**. If you want other users to see it (read-only), turn on **Shared with other users**.
3. Press **Add component**: the "New component" window opens (see below). Fill it in and press **Add**.
4. To place more components side by side: **Add to row 1** (up to 3 per row) or **New row** (up to 12 rows).
5. Press **Save** at the top right. The dashboard opens and you find it in the **Dashboard** list.

Nothing changes until you press **Save**; **Cancel** discards the changes.

#### The component

In the component window you choose, from top to bottom:

- **Title**: the name shown on the component (e.g. "Companies by qualification").
- **Data to aggregate**: Companies, Contacts or one of your custom objects.
- **Filter** (optional): press **Filter** and choose field, condition and value, as in the lists. Multiple filters combine with AND; on Date and DateTime fields you can also use **relative date literals** (`TODAY`, `LAST_MONTH`, `NEXT_N_DAYS:30` and the other available periods).
- **Group by** (optional): **up to 3 fields** (e.g. Qualification, then Province; **Add grouping**, the **X** removes one). You get one row for each combination of values, with one column per field; without groupings you get a single result, like a total. In charts the combinations become labels like "Contacted · TO".
- The number associated with the Qualification is available as the **Qualification order** dimension (or **Qualification order (company)** for Contacts) and as a numeric field for measures.
- **Measures**, from 1 to 3 (**Add measure**): for each a **Function** — Count, Sum, Average, Minimum, Maximum — and the **Field**. Sum, Average, Minimum and Maximum work only on numeric fields (e.g. Revenue, Employees); Count counts all rows or the filled values of a field.
- **Result order**: when you use groupings or measures, move the grouped fields and the measures up or down to choose the column order in the view and in exports. The order is saved with the report.
- **Visualization**: *Grid* always; *Bars*, *Lines* or *Pie* with at least one grouping (the pie uses the first measure, which must be Count or Sum). *Stacked bars* requires exactly two groupings and Count or Sum measures: the first creates the columns, the second stacks the series.
- **Preview**: at the bottom of the window, it updates by itself as you configure. If it does not appear, something is missing (e.g. the field of a measure).

**Examples**
- *How many companies per qualification*: Data = Companies, Group by = Qualification, Measure = Count, Visualization = Bars or Pie.
- *Companies by qualification and province*: Group by = Qualification + Province, Measure = Count, Visualization = Stacked bars. Each column represents a qualification and the segments show the provinces.
- *Total and average revenue*: Data = Companies, no grouping, two measures: Sum of Revenue and Average of Revenue.
- *Employees by province and qualification, contacted companies only*: filter on Qualification, Group by = Province + Qualification, Measure = Sum of Employees, Visualization = Grid.

With several measures each measure has **its own chart**: values of different scale (e.g. a count and a revenue in millions) do not share the same axis. The **Table** button on each chart shows the exact values; **Chart** goes back to the drawing. Charts show the first 12 main groups. Stacked bars stack the series of the second grouping; for readability they show the three largest series and collect the others in "Other".

#### Editing a dashboard

Open the dashboard from the list and press **Edit** (only if it is yours). Each component has a row of buttons:

- the **arrows** move the component left, right, to the row above or to the one below (a row holds at most 3 components; a grey arrow means it cannot go in that direction);
- the **pencil** reopens the component window;
- the **trash can** removes it.

You can also change **Name** and **Shared**. Press **Save** to confirm. The trash can next to **Edit** (outside edit mode) deletes the whole dashboard.

Dashboards shared by others appear in the list ("Shared by others") and open read-only; you cannot edit or delete them.

#### The original Home and your home

The home is the page that opens on sign-in and with the logo. By default it shows the **original Home**, a **read-only system** Dashboard (in the list it is called "Home" and has the badge "System · read-only"; it cannot be edited or deleted). Its sections — *Key numbers*, *Companies by qualification*, *Activity*, *Latest imports* — are **predefined components**.

**Customizing the home**: you duplicate it, edit the copy and replace the original Home with it.

1. On the home press **Customize** (or, in **Dashboard**, **Duplicate** on the "Home" row). A **private copy** ("Home (copy)") is created and opens.
2. Press **Edit**: reorder or remove components, add new components with aggregated data and, with **Or a predefined component**, bring back those of the original Home that you removed. **Save**.
3. Press **Use as home**. From now on, your home shows the copy, with the buttons **Open the dashboard** and **Restore the original Home**.

You can also use as home a dashboard **shared by others**, or **a single component**: in the dashboard press the **pin** at the top right of the component ("Show only this component on the home").

**Going back to the original Home**, at any time (even if you replaced it): **Restore the original Home** on the home, or in the **Dashboard** list the "On home: …" box → **Restore the original Home**, or open "Home" and press **Use as home**. Your copy stays in the list.

Any dashboard (yours or shared) can be **duplicated**: the copy is yours and private.

The choice is **personal**: changing your home does not change anyone else's. If the chosen dashboard is deleted, is no longer shared or the component no longer exists, your home returns to the original Home by itself.

### Reports

**Reports** extract detail (or grouped) rows from Companies, Contacts and custom objects, and are saved to reopen them. You find them in the **Reports** menu.

**List** — shows the reports you can see: yours and those shared by others read-only. The **search box** filters by name; the order is by **last opened report** (the history is saved in the browser, per user) and then by last update. For each report: *Open*, **Duplicate report** (creates your own **private** copy, "<name> (copy)", even from a shared or someone else's report), *Design* and, for the Admin, exporting the definition; *New report* and importing a definition are at the top.

**Viewing** — the summary at the top states source, **number of records**, columns, filters and relations. Below appears **Applied filters**: the report's filters explained in words ("Revenue is greater than "1000000"; City is empty"), so you understand what it includes without opening the designer. The table is paginated and **sorts by clicking the headers** (first click ascending, second descending, third goes back to the saved order; it also works in reports with grouping or measures, where you sort by grouped field or by measure). In reports the **company name** opens the Company, the **contact name** and a company's **main contact** open the Contact page. You export to CSV, XLSX or PDF (the PDF up to 8 columns and 300 rows).

**Design** — source (Company, Contact or a custom object), relations up to **three objects** (a 1:N relation repeats the row for each linked record), chosen and reorderable columns, filters with operator, sorting, and for aggregate reports **groupings, measures** (count, sum, average, minimum, maximum, total contacts of the company) and **measure conditions** (for example "Count > 1"). For Companies and Contacts the number associated with the Qualification is also available (**Qualification order**, or **Qualification order (company)** on Contacts), as column, filter and grouping. For Date and DateTime fields you can choose a specific date or a **relative date literal**.

In **Sorting** you can add several criteria, choose for each the **Ascending** or **Descending** direction and set their priority with the arrows. Order and directions are saved with the report and applied to the view and to exports.

In the **Columns to show** box, select the fields and use the **Move up** and **Move down** arrows to define the order: it is kept in the view and in exports. In **Group by**, search a field by name and select up to **four fields**; the search filters the list without removing the groupings already selected.

In aggregate reports, the **Result order** box lets you reorder grouping fields and measures together; this order too is kept in the view and in exports.

#### Relative date filters

In the filters of lists, saved views, reports and dashboard components you can choose, instead of a specific date, a period relative to the current date in Italian time (`Europe/Rome`). Fields that record an instant, such as **Created at**, include the whole local day even when its start falls on the previous UTC day. `TODAY`, `YESTERDAY`, `TOMORROW`, `LAST_WEEK` / `THIS_WEEK` / `NEXT_WEEK`, the same variants for month, quarter and year, plus `LAST_90_DAYS` and `NEXT_90_DAYS` are available.

For custom intervals `LAST_N_DAYS:n`, `NEXT_N_DAYS:n` and `N_DAYS_AGO:n` are supported, with equivalents for `WEEKS`, `MONTHS`, `QUARTERS` and `YEARS` (for example `LAST_N_DAYS:30` or `N_MONTHS_AGO:2`). Filters with ISO dates already saved keep working; fiscal literals are not available because the application does not configure fiscal calendars.

**Convert to view** — from the viewer, creates a **view** of the main object with the same columns, filters and sorting, and opens the list with that view. A view knows only the fields of its own object: columns, filters and sorting on linked records are not carried over and the window lists those left out; the exception is the **Company of a Contact report**, whose fields pass as `azienda.<field>`. Reports with groupings or measures cannot be converted (they produce rows that are not records).

### Recently visited pages

In the header, next to the sidebar button, the **two pages visited just before** the current one appear (with the clock icon): a click takes you back there, with the same filters and the same view. The name is that of the page (for example the report's or the company's name) or the menu entry. The history is saved in the browser, per user, and is not shared between devices; below 1024 px of width it is hidden.

### Company and Contact lists

Both lists (`/companies`, `/contacts`) have the same structure:

- **Free search**: each word is searched as a prefix (no need to type it whole), ignoring accents and case. On Contacts it also searches the company (company name, VAT number, CRM key); on Companies it also searches the names, emails and roles of Contacts. Text custom fields are included.
- **Contact list**: the **Company** column shows the company name by default and opens the Company page; you can also add the other company fields to columns and filters.
- **Company list**: the "Contacts" group exposes the **Main contact**'s data (name, role, email) in addition to No. of contacts and whether there is a contact with an email.
- **Filters**: multiple filters combine with AND. For each field suitable types and operators apply (contains, equals, greater/less, between two values, in list, is empty…). On Date and DateTime fields you can choose a specific date or a **relative date literal** such as `TODAY`, `YESTERDAY`, `THIS_MONTH` or `LAST_N_DAYS:30`; the initial operator "equal to" includes only the chosen period. Filters are edited by clicking the chip and, when leaving the Recent view, search all records. In the **Contacts** list you can also filter the fields of the **linked company** ("Company" group, labels ending in "(company)"), including its external keys and custom fields.
- **Sorting**: click on the column header (ascending → descending → none).
- **Columns**: *Columns* chooses which to show and in which order. The choice is remembered in the browser per user, list and View, survives page changes and reloads; when you save a View, columns and order also enter the shareable definition and the export. New default fields are added automatically, while those removed from the catalog are ignored.
- **Pagination**: 25/50/100/200 rows per page.
- **Selection**: tick rows, "select all rows of the page" or **Select all N results** (the whole query, not only the page). With an active selection the bulk actions appear: *Change qualification* (Companies only) and *Enrich*. In the **Contacts** tab of the Company page *Delete selected* is also available: it asks for confirmation, updates the list and keeps the deletion history.
- **New company / New contact**: from the Contact list, *New contact* lets you search and select the associated Company; from the Company page the context is already selected. The sectioned form includes custom fields and default values. A Company's first contact becomes the main one.
- **Export**: CSV or XLSX with **all** rows of the current query (not only the page) and only the visible columns.

### Saved views

*Save view…* stores search, filters, sorting and columns.

- Views are **personal**; they can be **shared** read-only with other users.
- The selector at the top has *All records*, *My views* and *Shared by others*; a dot indicates that the open view has been modified.
- *Save view* updates the current view; *Rename or share…* applies only to your own.
- **Deleting a view**: from the views menu each of your own views has the **Delete** action (trash icon at the end of the row), even if it is not the open one; deletion asks for confirmation, does not touch data and, if you were using that view, you go back to *All records*.
- A view can also be created **from a report** (*Convert to view*, see [Reports](#reports)) or proposed to the [assistant](#ai-assistant).
- Views are also used for **scheduling activities** (see [Administration › Enrichment](#administration--enrichment)).

Lists record **recent views**. The selector offers recently opened and recently modified records; system views can be used as a starting point without creating a personal view. Recording concerns only the user's navigation and does not change the record's history.

### Export

From a list's **Export** menu: CSV or XLSX. All rows of the query (current search + filters) are exported, and only the visible columns, in the order shown.

### Record page

Company and Contact have the same layout: a header with CRM key, main data and actions; then the **Enrichment in progress** panel (a row of chips with the jobs just launched, up to 30 minutes after they end, with a pop-up detail) and the **Proposals to review** box with Apply/Reject. The action **toolbar** (Enrich, Google and LinkedIn searches, website, share, suppression list, delete) is always at the **top right**, on the same line as the title, and takes little space; below 768 px of width it goes under the title. The same holds for the page of a custom-object record.

The tabs of **related data** (for example Activities, Opportunities) show a table with search and the **Columns** button: columns are chosen and reordered, and the choice is remembered in the browser, per user and record type. In the **Activities** tab of Companies and Contacts each row has a trash can that **deletes the activity immediately, without confirmation**. In the page of an email activity the **HTML body** is shown formatted as in the Visual mode of the template editor, read-only. Where related information appears (a dedicated tab or a list in the main page) is decided by the Admin in the object's layout (*Object Manager › Layout*). Notifications at the top close with a click.

**Company** — qualification changeable on the fly from the menu at the top (each change goes in the history), button to open the website, **Search on Google** (opens a search with the Company's name in a new tab), *Enrich* for the single record, the **Company type** field (which chooses the email template), deletion (Admin only: it also deletes its Contacts and all linked data, see below; the deletion stays in the history). Tabs:

- *Data*: core fields, custom fields and external keys; *Summary* lists all the fields of the section, with "—" when they have no value. In edit mode the form has **Save and Cancel also at the top**, because it is long. Below, the full-width *Record* box: CRM key and audit fields (created/updated, by whom and when).
- *Contacts*: list of Contacts with role, email, phone, verification outcomes, badges *Main* and *No longer at the company*; from here you add a Contact, make another one main, or delete a single contact or a selection of contacts. Each deletion asks for confirmation and respects permissions and relation constraints. The table shows **all rows of the page** (up to 50, adjustable), without inner scrolling; the warning "N of M contacts not contactable" is at the top of the page.
- *History*.

**Contact** — with the *Edit* button in the Data section you can update fields and relations; saving checks the record's version. Shown are personal data, contact (email, phone, LinkedIn), employment (role, employment status, declared company, verification dates), imported LinkedIn experiences, the Company it belongs to and history. The **pen** creates an Outlook draft; if the Admin has enabled direct sending, next to it is the **paper plane** (*Send email from Outlook*), which sends it right after a confirmation (see *Email in Outlook: drafts and direct sending*). Next to the email, the icon-only button **Exclude email** removes it from the active field and keeps it below in a separate list: email enrichments do not propose excluded addresses again. To count them in a Contact Report or View there are the columns **No. of excluded emails** and **Excluded emails** (Checks group), visible to those who can read the Email. The **Company qualification** appears among the page fields, as a default column of the list and as a Contact field in Reports, with no need for the Company relation. In the **bulk update** of the Contact list you can assign it: the value goes to the Qualification of the Company of each selected contact.

**Relation fields** show the linked record and the inverse list in the page. Inverse lists are paginated; from a page you can add, edit or unlink the links allowed by the relation type.

**Cascade deletion**: deleting a Company or a Contact also removes the linked data — the Company's Contacts, external keys, LinkedIn experiences and snapshots, Feed events, job items, Proposals, the record's shares, import and bulk-update rows; Relations are unlinked (and deletion is blocked if someone else points to the record). The Change history (with the deletion row) and the Black list / GDPR exclusions **remain**, because an objection must not be lost.

**History**: one row for each changed field (old → new), with date, user, operation (Inserted/Modified/Deleted/Event) and **Origin**: `User`, `Import #N`, `Job #N` (enrichment) or `System`. Filterable by field and by user, 100 rows per page. *Event* rows tell the outcomes of enrichments (including anomalies and warnings) and are highlighted in yellow/red.

### Email in Outlook: drafts and direct sending

Creates **drafts** in the user's Outlook Drafts folder (Microsoft Graph): the user reviews and sends from Outlook. If the Admin enables it, the same emails can also be **sent directly**, always after a confirmation.

**Configuration (Admin)** — *Setup › Outlook / Office 365*: Tenant ID, Client ID, client secret (encrypted, separate from the SharePoint one) and a switch; a second switch, *Allow direct sending of emails*, enables sending (see *Direct sending* below). The Entra ID app must have the delegated permissions `Mail.ReadWrite`, `User.Read` and `offline_access`, plus `Mail.Send` if direct sending is enabled; the redirect URI to register is shown on the page (`/api/integrazioni/email/callback`). What to ask your IT department: the Outlook IT-request note in the project documentation.

**Linking (each user)** — *User settings › Office 365*: "Sign in with Microsoft". If the tenant requires administrator approval, the page explains it ("Consent not granted or pending approval") and shows Microsoft's raw error. Here you also edit the **signature**: *Visual* or *HTML* editor, up to 10,000 characters, appended at the end of every draft, right below the body (no separator).

**Single draft** — from the Contact page, the **pen** next to the email. It is never disabled: if the draft is not available (integration off, account not linked, unreadable secret, contact not contactable) the dialog lists the **reasons with technical detail**. The dialog has the template, the subject, the **Body with visual editor** on the left and the **preview with signature** on the right (50% each if space allows) and always-visible buttons. When Graph confirms the draft it opens in Outlook, the window closes and the **Company moves from "To be evaluated" to "Email draft created"**, only if it is still "To be evaluated"; with any other qualification nothing changes. The suppression-list barrier applies at creation. Under the title the dialog shows the contact's **Company type** (the one that chooses the template). The **signature** is appended directly under the body, with a simple line break, without a dash separator.

Before creating a draft or sending, AntiCRM checks the syntactic format of the address. If the one saved on the Contact is malformed, it removes it from the Email field, records it among the excluded addresses and queues **Guess email** (without duplicating an already active job); the Outlook operation is rejected and does not start. The check looks at structure and length limits, not at whether the mailbox exists.

**Bulk drafts** — in the Company list, select rows and use the **envelope** (*Create Outlook drafts*). The dialog shows a table **per Company type**: number of companies, the template that will be used (editable) and a **warning** icon if the type-specific template is missing (the default generic one, or the first available, is proposed). Companies without a type form the "Unclassified" row. The summary says how many companies have no contact with an email (skipped) and how many are not "To be evaluated" (draft created, qualification unchanged). On confirmation a **background job** starts: one draft per company, to the **main contact** (or the first other contact with an email), one at a time (about 3 seconds each), with no other interaction; follow it from *Activities*. It is not available from the *Enrich* menu nor from the Company page.

**Email log** — every draft created (single or bulk, from the page, from the assistant or from the job), every email sent directly from Outlook and every commercial email sent from the CRM is recorded as an **Activity** of type *Email*, **linked to the recipient Contact and Company** (even if the request gives only the address). The *Status* says how it went: *Draft in Outlook*, *Sent* (email sent from the CRM or sent directly from Outlook), *Error* or *Delivery failure*, with subject, body and, for drafts, the link to Outlook. After a direct send the job *Check Outlook delivery* starts: it checks the Inbox and all folders called *Errors* of the sender for delivery-failure reports and, if it finds them, updates the Activities and marks the recognized report as read. Other messages are not modified. Single sends have a dedicated job; a bulk send creates a single job with one item per recipient, which starts checking after the send ends. An Admin can also schedule *Check Outlook delivery* on a saved Activity view: each run considers the *Sent* emails sent from Outlook, linked to a Contact and not yet checked, using the Outlook mailbox of the Activity's owner. At the end the *Delivery checked* field avoids repeating the check in later runs. An email to an address that is not a Contact is neither recorded nor monitored; a request blocked by the suppression list leaves no activity because no email was created.

When a draft is sent manually from Outlook, AntiCRM does not detect it by itself. From the **Activities** list you can filter by *Type = Email* and *Created at ≥ TODAY*, select all results and start *Check the view's emails*; the same action is available on the current selection. Emails linked to a Contact in the *Sent* or *Delivery failure* state can be checked; for Outlook drafts you need to confirm they were already sent. The job looks in the Inbox and in the *Errors* folders for reports that match recipient and subject, without examining other emails in the mailbox. If it finds a report, it updates the activity and puts the company back to *To be evaluated* when it was still *Contacted by email*. Mailboxes recognized as nonexistent are excluded automatically; for other errors a proposal to exclude the address remains available. Activities already marked *Delivery failure* can thus be re-checked from the selection without resending the email.

If the report says the mailbox does not exist, AntiCRM excludes the address from the Contact, moves the company from *Contacted by email* back to *To be evaluated* and starts *Guess email*. Other delivery errors produce a proposal to review: applying it confirms the delivery failure, with the same effects; rejecting it keeps the address.

**Assistant drafts** — the model does not know the recipient: in the text it uses the placeholders `{{nome}}`, `{{cognome}}`, `{{azienda}}`, which AntiCRM fills in with the contact that has that address before asking for confirmation (the summary shows the real first name, last name and company). If the greeting quotes a name different from the recipient's, or a nonexistent placeholder appears, the proposal is **rejected** and no draft is prepared.

**Direct sending** — with *Allow direct sending of emails* on in *Setup › Outlook / Office 365* (the delegated permission `Mail.Send` is needed in the Entra app), the Contact page shows a second button next to the pen, the **paper plane** (*Send email from Outlook*): it opens the same dialog (template, subject, body, preview) titled "Send email from Outlook", with the **Send email** button instead of *Create Outlook draft*. The bulk dialog on Companies has **Send email** next to *Create drafts*. Both ask for confirmation. The path is that of drafts (template, signature, suppression list, activity), but the message goes out immediately from the user's mailbox and stays in *Sent Items*; the activity is *Sent* and, after Outlook confirms the send, the Company's qualification always becomes "Contacted by email". Whoever linked the account before enabling must link it again: until they do, sending asks to relink, while drafts keep working. The AI assistant only prepares drafts.

**If direct sending does not appear**:

- *I do not see the switch in Setup*: it appears only with **"Enable Outlook email drafts"** on, below the redirect URI. After turning it on press **Save**.
- *The Contact only has the pen*: the paper plane appears next to the pen only with direct sending active and saved. Reload the page, because the Outlook state is read once and stays in memory until reload.
- *Send email is grey*: the subject is empty, the contact is in the suppression list, or the Microsoft account is not linked or not usable (the dialog lists the reasons).
- *Sending asks to relink the account*: redo "Sign in with Microsoft" in *User settings › Office 365* to grant `Mail.Send`; if Microsoft refuses, the permission is missing in the Entra app or the administrator's consent is missing.

**Diagnostics** — every event of the integration is in the **System log** (category `Office365`): configuration saved or rejected, start and callback of the sign-in (with Entra code and request-id), draft created or failed (with Graph code and request-id), send succeeded or failed (`office365.invio.*`), job created, draft or email created/skipped/failed per company. Search "office365" in *Setup › System log*. The service limits are those of Microsoft Graph throttling.

### Personal email templates and Company type

*User settings › Email templates*. Each user has **their own** templates (name, subject, HTML body, optional company type, default, active); others do not see them. Placeholders: `{{nome}}`, `{{cognome}}`, `{{azienda}}`, `{{email}}` (and `{{contact.firstName}}`, `{{contact.lastName}}`, `{{company.name}}`); values are always HTML-escaped. In the Outlook draft the contact's first and last name come out capitalized ("MARIO rossi" → "Mario Rossi").

- **HTML 1:1**: the body is saved and used **as is**, without added containers or attributes (even complete documents with `<head>` and `<style>`). The server removes only active markup (script, iframe, `on*` handlers, `javascript:`). The *Visual* editor edits only the content of the `<body>`; for delicate markup (tables, Outlook conditionals) use the *HTML* mode, because the browser may rewrite the markup when editing visually.
- **Which template is used**: among active templates, first the one for the **Company type** (the default, then the most recent), then the **generic default**. The same criterion applies to the single draft and to the list of bulk drafts.
- **Preview with signature**: the editor's preview appends your signature below the body, as in the Outlook draft, and says so in the title ("with signature"); the signature is not saved in the template.
- **Duplicate**: each template card has the *Duplicate* button, which creates "<name> (copy)" with the same subject, body, company type and active state; the copy is **never the default**, so it does not change the template in use until you decide.
- **Company type** (`Azienda.TipoAzienda`: System Integrator, Software House, Consulting, Agency, Reseller, Customer, Other): empty for unclassified companies. It is set by hand, from import, or with the **Classify company type** enrichment (see *Enrichment*).

### Import

*Administration › Import* (Admin only: the menu entry and the import APIs are closed to other users). The wizard has five steps and **saves nothing until you confirm the preview**.

1. **File**: `.xlsx`, `.xlsm`, `.csv`, `.txt` (limit `ANTICRM_IMPORT_MAX_MB`, 25 MB by default). If the file has several sheets you choose the one to use; formulas are read with their calculated value.
2. **Columns**: each file column is associated with a CRM field (or more than one); next to the name is the Excel sheet letter, to find it again in the source file. Associations are proposed based on the column name and must be checked. *Replace values…* applies transformations to a column (e.g. `NO` → `Not contactable`, or "other values become empty"; the comparison ignores case and spaces). *Save as template* stores mapping and transformations, reusable with *Apply a saved template* on files of the same format. A column made of formulas can become a **calculated field**: the formula is translated onto the associated fields and remains editable by hand — *Usable fields* lists the fields that can be cited with `[key]` (clicks write them at the cursor) and *Check* shows the value on a real record. As long as a draft has no formula, "Continue" stays disabled and the warning says what to complete or remove.
3. **Options**:
   - **Matching key**: the field used to recognize an existing Company — VAT number, CRM key or an external key (e.g. a reportaziende.it page). You can choose only among those present in the mapping; without a mapped key the import does not start.
   - **Mode**: *Insert only* (creates new ones, skips existing ones), *Update only* (updates existing ones, skips others), *Upsert* (updates if there is a match, otherwise creates).
   - For each mapped column, **Existing value** decides whether to always *overwrite* the value already in the CRM (default) or *leave it unchanged* and fill only empty fields.
   - For each mapped column, **Empty cells** decides whether to follow the general option, leave the value unchanged or clear it. This choice is independent of overwriting non-empty values.
   - **Empty cells clear the existing value**: if you do not tick it, an empty cell leaves the data as it was.
   - **Create qualifications that do not exist** (Admin only): otherwise a qualification not in the list is a row error.
   - *Go to preview*: analyzes the file and shows a **preview** without touching data. The actions are at the top and bottom of the page, because the mapping table can be long.
4. **Result preview**: counts by outcome (rows, new, updated, unchanged, skipped, errors and conflicts, with warnings), list of rows with field-by-field differences, filter by outcome and *Download CSV report*. From here *Apply N changes* or *Cancel import* (which applies only to the preview: after applying there is no "undo").
5. **Done**: summary, a shortcut to launch enrichment right away on the imported records and a link to the batch detail.

Matching rules worth knowing:

- A row **without a key** can create a new Company, but if a Company with the same company name already exists it becomes a **conflict** (to avoid duplicates).
- The row's Contact is searched **within the Company found**, in this order: the Contact's CRM key, email, normalized first and last name. A new Contact of a Company with no other contacts becomes *Main*; without a name but with an email, it takes the email as its name (e.g. `info@…`).
- A problem with the Contact **does not block the Company**: it becomes a warning and the row is imported.
- Only essential fields block the row: company name, VAT number, qualification; for other fields an invalid value is reported as a **warning** and the value stays what it was.
- Typical warnings: invalid VAT check digit, external key already used by another Company (it stays with whoever already has it), non-essential fields not applied.

Under the wizard, two boxes update the commercial status starting from a CSV of emails exported from the sending tool. You upload the file, choose the column with the emails (proposed automatically when possible) and import; the summary says how many emails were read, how many Contacts were found and which emails match nobody.

- **Email send errors** (bounces): the Contact's email is **excluded** and will not be proposed again by enrichment, the Company goes back to *To be evaluated* (unless it is *Not contactable*) and a **Guess email** job is queued to look for an alternative address.
- **Email sends**: the Contact's Company moves to *Contacted by email* if it was *To be evaluated* or *Email draft created*; other qualifications do not change. Emails sent directly from Outlook update the qualification by themselves, with no need to import them.

At the bottom of the page **Recent imports** lists the batches (up to 200) with file, key and mode, outcome and user; the batch detail shows the same rows as the preview, even after applying.

#### Importing enrichment caches

`tools/import_enrichment.py` reads the `cache*` folders of the `lead-list-enrichment` project, aggregates the versions of the same VAT number and uses AntiCrm's authenticated API. It never writes the SQLite file directly: it keeps validations, permissions, external keys and history. For safety the default command is a preview and creates an Excel with the sheets `Differences`, `Companies`, `Contacts`, `Source conflicts` and `Errors`:

```bash
python3 -m pip install requests openpyxl
python3 tools/import_enrichment.py \
  --source-dir /path/to/lead-list-enrichment \
  --report /tmp/anticrm-enrichment.xlsx
```

Set `ANTICRM_URL`, `ANTICRM_EMAIL` and `ANTICRM_PASSWORD` (`ADMIN_EMAIL` and `ADMIN_PASSWORD` are also accepted), or use the password prompt. Only after checking the sheet can you add `--apply`. The import adds only empty fields; values already present are reported in the Excel but not overwritten. `--existing-only` limits the plan to Companies already present and ignores new ones; `--new-only` does the opposite and considers only Companies with no VAT-number match. The two flags are mutually exclusive. For a limited trial `--piva`, `--max-companies`, `--max-contacts`, `--contact-offset` and `--target-only` are available. See `import_enrichment_readme.md` for details.

### Qualifications, custom fields, calculated fields and external keys

All in *Administration*, Admin only.

- **Qualifications**: the commercial statuses of the Company (name, colour, order, active). A qualification in use is **deactivated**, not deleted; it no longer appears in the dropdowns but stays on the records that use it.
- **Object Manager**: in *Setup › Administration › Object Manager* you see all objects, standard (Company, Contact) and custom, with their fields, relations, calculated fields, validation rules and actions. In the *Layout* tab you also configure related information: for each group you choose the dedicated tab or the list in the main page. You create custom objects and fields, change labels and visibility of standard fields, and delete objects and fields with an impact preview; an object used by reports or dashboards cannot be deleted until it no longer is.
- **Action validation**: required fields and the rules associated with the record type are checked by the server before creating or applying an action; the interface shows the error on the field concerned.
- **Quick queries**: a read-only SQL editor on the database, one `SELECT` at a time, with table schema and results; for the analyses that reports do not cover.
- **Danger Zone**: backup, restore, re-importable export and database reset. **Data export**: downloads an `.xlsx` in the import wizard's format (`All companies`), with one row per Company and the main Contact's data. **Backup**: consistent copy of the SQLite file, saved in `data/backup` and downloadable (a backup is a single file). **Restore**: you choose one of the `.db` files present in `data` or `data/backup` — the list says whether it is an AntiCRM database, the last migration and how many companies it contains — and the database in use is replaced, after saving a `pre-restore` copy. **Reset**: deletes companies, contacts, leads, opportunities, custom-object records and their links, feed events, employment snapshots, bulk updates, history, proposals, activities and imports, leaving users, qualifications, fields, custom-object definitions, views, reports, dashboards, schedules, settings and GDPR evidence (consents, exclusions, requests). Destructive operations require a written confirmation, and restore/reset are blocked if activities are running.
- **External keys**: categories of identifiers from other systems (e.g. `reportaziende_url`, `dominio_sito`), with a **normalization** — Text (lowercase, trimmed), URL (without `https://`, `www.` and trailing slash), Domain (host only). The code cannot be changed after creation. A key of the same type can be used by only one Company.

### Enrichment

These are the automatic operations on Contacts and Companies. They run **in the background**, do not block navigation and several can be launched together.

> **An aid, not a guarantee of accuracy.** Enrichment collects and compares information from external sources, but does not claim to always return precise or complete data. Many companies take little care of their online presence or do not update it out of laziness or neglect; so search too can produce inaccurate results. Always check sources and evidence before applying a proposal or using the data.

**How they are launched**

- From a record's **page**: *Enrich* (a single operation or "All available enrichments").
- From the **list**: select records and use *Enrich*; the selection can be the whole query ("Select all N results", up to 20,000 records per command).
- On just-imported records, from the last step of the wizard.
- Automatically, from **scheduled activities**.
- Automatically **on every save**: a Company created or modified that is left without a Company type queues "Classify company type" (a system job, without duplicating items already queued); a Contact that becomes main without an email queues "Guess email". Both can be turned off from *Administration › Enrichment*.

**What each enrichment does**

| Enrichment | Entity | Prerequisites | What it produces |
|---|---|---|---|
| **Search on LinkedIn** | Contact | LinkedIn cookie | Proposes the **link** to the profile found by name + company (among current employees if the company page is known). If the record already has a LinkedIn URL, it confirms it without searching. |
| **Import from LinkedIn** | Contact | LinkedIn link | Updates headline, location and profile id; proposes **experiences** and **role** (from the current experience or the headline). |
| **Check employment** | Contact | LinkedIn link | Writes the outcome (Confirmed, Changed, Uncertain), declared company and date. If the contact turns out to be elsewhere, it warns and proposes deactivating them. |
| **Guess email** | Contact | first and last name + company domain | Tries the first.last variants on the domain (`dominio_sito` key or the website's host) and proposes the one accepted by the mail server. It skips emails the user excluded by hand ("Exclude email from future proposals"): the best one is the first not excluded. |
| **Verify email** | Contact | email present | SMTP probe up to `RCPT TO` (it sends nothing) and writes outcome, confidence and date. If the address is rejected, it tries the variants and proposes the accepted one. |
| **Find and verify company website** | Company | Company name (the VAT number confirms with confidence 100) | If the website is missing, it first searches by **building domains from the name** (guesses: `name.it`, `name.com`, with and without hyphens, with the acronym) and then on the web with company name and city, without using the VAT number in the search. Domains found are verified only if **relevant** to the name: chamber-of-commerce portals and the engines' fallback content (when a query has no real results) are noted as *discarded* without downloading them. It checks the VAT number on the homepage and information pages; if it is not published, the second test is **name in the text + city** on the page. If the company's LinkedIn page is already present or is found among the results, it also reads the website declared in the *About* tab. With the exact VAT number it proposes the website with confidence 100; if LinkedIn indicates the domain or the VAT number has a **one-digit typo**, the proposal is worth 80; with only the second test (name and city) it is worth 70; if name and city match but the site publishes **another VAT number** (reorganization, parent company) it is worth 60, and if only the **domain matches the name**, the name is in the title and the page is in Italian it is worth 50: these proposals are always reviewed by hand. Parked or for-sale domains and guessed ones that do not exist in DNS are not read. It also works **without a VAT number**: if name and city (or phone) appear on the site it proposes with confidence at most 70, always to be reviewed. Candidates also include the "dominio_sito" key and the domain of the Contacts' emails. It writes the status in `Website check status`. |
| **Find LinkedIn page** | Company | LinkedIn cookie | Finds the company page (link on the website → X-ray web search by company name and domain → slugs derived from the name → LinkedIn internal search) and proposes the URL in the **Company LinkedIn page** field. If a job ad's URL contains an explicit company ID (`companyId`, `f_C` or URN), it tries the page `linkedin.com/company/<id>` without opening the ad; its numeric ID is not confused with the company's. For each candidate it reads the **headquarters** (country and city) from the LinkedIn company page: namesakes headquartered in another country are **discarded** (`paese_diverso`), because an Italian registry record cannot be a foreign company. It also tries confirmation with the website declared in the "About" tab; if the registry website is not confirmed by the VAT check (or is missing), the confidence is capped below the threshold and the page remains to be reviewed by hand. The X-ray search goes through the web engines configured in the app, with no searches of personal profiles. A page is proposed only if something beyond the name ties it to the company: VAT number on the website that the page declares, domain already used by the company (contacts' emails), same city; a foreign legal form (`LLC`, `Ltd`…), a different headquarters or website and only vaguely similar names discard it, and a common word alone ("Icon", "R4") is not enough. |
| **Find website from LinkedIn** | Company | LinkedIn cookie + known company page | Reads the website declared in the "About" tab of the company's LinkedIn page and proposes it as **Website** with confidence 90. First it compares the country of the page's headquarters with that of the record: if they differ the page is almost certainly not the company's, the website is not read and **unlinking the LinkedIn page** is proposed (a proposal to confirm by hand, never applied automatically) with the assessment in the evidence. The same applies, with lower confidence (70), if the country matches but the page's city is different and not even the province matches (the same province counts as the same area). It proposes nothing if the tab publishes no website or if the domain is already the registry one. Without a LinkedIn page it is skipped: launch it after *Find LinkedIn page*, which precedes it in *All enrichments*. |
| **Find Main Contact** | Company | Contacts already present; at least one recognized Target role | If there is no main contact, assigns the contact with the best priority according to the current order of **Target roles**, using the same rule as *Find contacts*. It neither searches for nor creates new contacts. To launch it in bulk, filter Companies by **Main contact id → is empty**, select the results and use *Enrich*. |
| **Re-evaluate Main Contact** | Company | at least 2 active Contacts; at least one in the Target roles | Reassigns the main contact according to the **current** order of **Target roles**, even if the Company already has one (it creates no proposals: the change is direct). Only **active** Contacts count: not deactivated, not left the company according to the employment check and without GDPR erasure. The main contact changes if missing or if an active Contact has a better priority (on a tie the current one stays; a deactivated or departed main contact is overtaken by anyone in the Roles). If it changes, the **Qualification** moves to **"To be re-evaluated"**, but only if it was "To be evaluated", "Contacted by email" or "Contacted via LinkedIn"; the others stay. It is launched with *Enrich* on a Company view or as a Schedule on a view. |
| **Website and Main Contact with Reportaziende** | Company | external key `reportaziende_url` (reportaziende.it page); credentials `REPORTAZIENDE_USERNAME`/`REPORTAZIENDE_PASSWORD`; "Use public SOCKS5 proxies" on in *Settings › Enrichment* | Opens the Company's reportaziende.it page through a proxy. The declared **website**, a reliable source, goes **directly** into the Website field (no proposal); if the page declares more than one it writes the first and flags the others as an anomaly. Among the **legal officers** it chooses the contact person — first whoever is in the **Target roles** according to their order, usually the CEO or Director — and adds them as a **Contact** with the office as Role, if there is not already a Contact with the same name. If they are the only Contact they become **main**; otherwise the rule of *Find contacts* applies (main if missing, replacement proposal if they have a better priority). If the subscription shows neither website nor officers, the Company is skipped as *Not found*. |
| **Find contacts** | Company | LinkedIn cookie + known company page | Reads the people of the company page (first a search targeted at top roles — CEO, Founder, Owner, President, Director… — so the top person falls within the limit even in a large company, then the generic search by relevance; with fallbacks on the people tab and on employee blocks; at most *Contacts imported per company*, 50 by default) and **imports them all as Contacts**, skipping anyone already a Contact of the company. Whoever has a role in the **Target roles** receives its category: in the Company page they have a badge with the priority and sit at the top, after the main one. If the company has no **Main contact**, the first in the ranking becomes it. If it has one and the first in the ranking has a better priority (or the main one is not in the Target roles), it creates a **replacement proposal** to accept or reject: the main contact does not change by itself. Choosing a main contact by hand closes open proposals. For contacts already present it also reads the profile: if in the last month they started a new position at the same company, the role change goes to the **Feed** as an event to confirm. |
| **Find contacts Light** | Company | LinkedIn cookie + known company page | Like *Find contacts*, but searches only **up to 3 people in the Target roles** with very few requests to LinkedIn: first the web search, then at most one LinkedIn search targeted at the Target roles and one page of the generic search. It reads the profile only of the candidates to import that the headline does not confirm (at most 3); whoever is found on the web is imported only if the profile confirms the employment. It does not check position changes of contacts already present. The summary says how many searches and reads it did. It can be **scheduled** and respects the LinkedIn hourly cap: it stops and resumes by itself. |
| **Company profile (AI)** | Company | model key (`ANTHROPIC_API_KEY` or `OPENAI_API_KEY`) | Reads website and web search and proposes, **each as a separate proposal**, the description of services, data/database skills and partnerships (the group only if nothing else is found). If the website has a **page dedicated to partners** (`/partners`, "Become a partner", resellers…) it reads it first and the partnerships start with "Structured partner process" and the page URL. Sources stay in the evidence of each proposal. |
| **Classify company type** | Company | none (company fields) | Derives the **Company type** from service description, skills, partnerships, company name, sector and notes with **weighted keywords**, locally and in milliseconds. The type with the highest score wins if it exceeds a minimum threshold and leads the second; it **writes directly** (no proposal). Without clear signals it writes nothing and the Type stays empty. "Other" is never assigned; an existing Type is not overwritten. The summary reports the words found and the field. |
| **Contact's personal email** | Company | main contact (identified if missing) with generic email, first and last name, company domain | If the main contact's email is **generic** (`info@`, `contacts@`…), it tries the first.last variants on the domain via SMTP and proposes the one **accepted by the server** in place of the generic one (threshold 90, in *Setup › Enrichment*; on a catch-all domain it stays to be approved). When the proposal is applied, the old generic email is **marked as excluded** and not proposed again. If no variant is confirmed the generic one stays. Launch it from the Company list filtering "Main contact generic email = yes". |
| **Create Outlook drafts** | Company | Outlook account linked and integration active | Creates one draft per company to the main contact, with the template chosen for its Company type. Launched from the **envelope** in the Company list, not from the *Enrich* menu (see *Email in Outlook: drafts and direct sending*). |
| **Send email from Outlook** | Company | as above, plus direct sending enabled by the Admin and account linked with `Mail.Send` | Like *Create Outlook drafts*, but the email goes out immediately from the user's mailbox. Launched with **Send email** in the same envelope dialog, after a confirmation. The Company moves to *Contacted by email* if it was *To be evaluated* or *Email draft created*. If the outcome is uncertain (timeout or server error) it does not retry by itself: check *Sent Items* before trying again. |

Each enrichment can be **skipped** (a prerequisite is missing) or produce an **anomaly**: not an error, but an outcome to look at (rejected email, no sufficiently similar profile, catch-all, unreachable website…). Anomalies and outcomes appear in the record's panel, in the job detail and in the history as *Event* rows. Each processed record also receives an **explicit outcome** with a stable code (Processed, No change, Missing prerequisite, Not found, To confirm, Different data, Source unreachable, Search unavailable, Resource blocked, Error…), so difficulties can be counted and compared between jobs.

The list of roles that *Find contacts* searches — with their priority — is in the page **Administration › Roles**: you can **reorder the categories** by dragging (or with the arrows, for the keyboard) and the order is saved from the page; changing it immediately changes the Contacts' priority (columns *Target role* and *Role priority* in the Contact list, order in the Company page) without rewriting them. From each Contact's Role, even one entered by hand or imported, the *Target role* and the general *Role category* (CEO, CFO, Sales, IT…, read-only, with "Other" for unrecognized roles) are computed. The order is unique for the whole installation and only administrators change it: other users see the list read-only.

The model for **Company profile (AI)** is chosen from *Settings › Language model* (or from the environment variables `ANTHROPIC_API_KEY`/`OPENAI_API_KEY`, with `OPENAI_BASE_URL` and the related models, and `LLM_PROVIDER` to force the provider). The change takes effect immediately, without restarting; the model in use appears in the proposals' evidence and in *Settings › Diagnostics*.

**All available enrichments**

A single command that creates a job per type and chains them where one depends on another, so the order is always sensible:

- **Contacts**: Search on LinkedIn → Import from LinkedIn and Check employment; Guess email → Verify email.
- **Companies**: Find and verify company website → Find LinkedIn page → Find website from LinkedIn and Find contacts → Contact's personal email; Find and verify company website → Company profile (AI) → Classify company type; *Website and Main Contact with Reportaziende* starts right away, without waiting for the others. *Find Main Contact* remains a separate action to launch on filtered Companies without a main contact; *Re-evaluate Main Contact* is a separate action to launch (or schedule) on a Company view, for example after changing the order of the Target roles.

A step that is not available (e.g. the LinkedIn cookie is missing) is listed as such and skipped; if the step it depended on is skipped, the next one starts anyway as soon as possible.

**Where to follow progress**

- **Activities** (see below) and the *Enrichment in progress* panel in the record page.
- An **anomaly** produces an on-screen warning and a row in the history; **paused jobs** (e.g. LinkedIn blocked) are resumed from *Activities*.

### Auto-apply thresholds

*Administration › Enrichment* (Admin only). Each enrichment has a **threshold** from 0 to 100 that decides whether the result applies by itself or passes through you.

How it works, in short:

1. The enrichment computes a **confidence** (0–100) for each value it proposes. It is an indicator of the comparison performed, not a guarantee of correctness.
2. If the confidence is **greater than or equal to the threshold**, the value is **applied immediately** and tracked in the history (`Origin = Job #N`, the user who launched the job).
3. Below the threshold the change stays a **pending Proposal**: you find it in *Proposals* or in the record page box, with Apply/Reject.
4. **Empty threshold = never automatic**: that change always requires confirmation. A value of `0` instead applies everything.

What the confidence measures, type by type, and the default values:

| Enrichment | Meaning of the confidence | Default |
|---|---|---|
| Guess email | confidence of the variant accepted by the mail server | 90 |
| Search on LinkedIn | similarity score of the profile (name, company, role, location) | 85 |
| Import from LinkedIn | 85 role from the current experience, 70 role from the headline, 95 experiences | 80 |
| Check employment | confidence that the contact no longer works at the company | never (empty) |
| Find and verify company website | 96 if the site publishes the expected VAT number, 80 if LinkedIn indicates it or if the VAT number has a one-digit typo, 70 if name and city match (second test) | 95 |
| Find LinkedIn page | confidence of the name/site/city comparison (0–1, scaled to 0–100) | 85 |
| Company profile (AI) | 70 for each AI summary; it applies by itself only if the field is empty, otherwise it stays to be confirmed | 70 |
| Verify email | confidence of the address accepted in place of the rejected one | never (empty: the thresholds page does not show it) |

Good to know:

- The threshold applies per **enrichment type**, not per single field: in the case of *Import from LinkedIn* it means that at 80 the experiences and the role from the current experience pass by themselves, while the role deduced from the headline (70) stays in Proposals.
- Updates that **do not change** a field do not go through Proposals: verification dates, employment outcome, declared company, headline and location. They are updated anyway, even below threshold.
- A new proposal on the same field makes the previous still-open one **Superseded**; a proposal equal to the value already present is not created.
- If the automatic application of a proposal fails validation (e.g. a value not accepted by a field), the proposal **stays pending** and you find it in *Proposals*.

### Proposals

*Enrichment › Proposals* collects the suggested changes that did not pass the threshold.

- Columns: record (Company or Contact and the enrichment's name, with the **Company's city and province**), proposed value (with the current one struck through), confidence and evidence. **Addresses are links** (LinkedIn page, website, sources): they open in a new window, so you can check the link before applying. The same applies to values and evidence in the Proposals box in a record's page and to job outcomes in *Activities*.
- Filters: by enrichment and by **minimum confidence**; from a job's detail the "Proposals of this job" link shows only its own. The list is paginated at **50 proposals per page**. **Refresh proposals** reloads the list without losing filters or selection and reports loading and any errors.
- Each row exposes the icon-only actions **Apply** and **Reject** (with tooltip and accessible name); you can also apply or reject **in bulk** (at most 5,000 at a time). During application "Please wait…" appears with the progress of the corrections processed; if a proposal fails, the others go on and the errors are listed.
- Applied proposals go in the history as changes with origin *Enrichment*; rejected ones leave the pending list.
- Enrichments consult the record's rejected Proposals: the **same field and value** receives a **60% relative penalty on confidence** (90 → 36), explained in the evidence. The penalty is applied once to the new score, even if the value was rejected several times, comes from another enrichment or the previous job was deleted. A value already rejected is **not applied automatically**, even with a low threshold: the user can still accept it by hand. Other records, fields and values are not penalized. For LinkedIn profiles the profile's identity counts, not changes of headline or location.

### Activities

*Activities › Enrichment jobs* is the queue of background jobs.

- **List**: type and description (e.g. "Verify email on 240 records"), **the record** for single jobs (clickable name), status and **outcome**. For bulk jobs it shows the count of explicit outcomes; for single ones the summary, any error or failure reason and clickable links. The **Progress** column groups progress bar, who launched the job and date; long outcomes wrap. The list updates by itself.
- **States**: Queued, Running, Paused (e.g. LinkedIn blocked, with the reason), Completed, Failed, Cancelled.
- **Actions**: Pause, Resume, **Restart** (for a Cancelled job: the items not yet processed go back in the queue), **Redo activity** (to relaunch all records of a completed job creating a new activity), Retry failed (for jobs that ended with errors), Cancel. The Admin can delete completed jobs immediately one by one, with **Delete completed** or with **Clear all**, without an additional confirmation. At the top of the page **Stop all** cancels all active jobs (queued, running or paused) at once, after a confirmation. You can manage your own jobs; the Admin can manage all.
- **Job detail**: **outcome summary** in a table with the number for each outcome (difficulties in red or yellow); a click on a row filters the records on that outcome. If the outcome has pending proposals, the same row offers the icon-only actions **Apply** and **Reject**. Below, outcome record by record (100 per page) with the outcome label, attempts, message and the **full output** returned by the enrichment; the reference to the proposals opens directly those generated by the job.
- Transient errors are retried with increasing waits; "not found" is not retried. A LinkedIn block puts **all** LinkedIn jobs **on pause** and the warning appears on the *Setup › LinkedIn* page of the user who launched them, until the cookie is updated.

### Bin (Cestino)

The **Bin** (*Bin* entry in the *General* menu, address `/cestino`) is available to **all users** and keeps deleted items for **15 days**.

**Records** (for everyone): deleted Companies, Contacts and custom-object records.
- Each user sees **only the records they deleted or own**; the Admin sees everything. Companies are seen and restored only by the Admin, because only the Admin deletes them. An entry you cannot see answers "not present", like an invisible record.
- The list shows title, type, when and by whom it was deleted, when it expires: **never the field values**, so fields hidden by role stay hidden.
- **Restore** recreates the record with the same Ids, the data, a Company's Contacts, a Contact's related records, the shares and outgoing links. A Contact comes back only if its Company exists: otherwise restore the Company first. If in the meantime another record exists with the same key (CRM code, VAT number, email) the restore answers with a conflict and changes nothing. The restore appears in the History.
- **Delete permanently** (and **Empty the bin**) immediately delete the entries you see.
- Derived data does not come back: Feed events, Proposals, enrichment activities, import and bulk-update rows, employment snapshots, LinkedIn cache. The History, the Black list and the GDPR Exclusions do not change.
- The **GDPR erasure** of a Contact and the Danger Zone's data reset do not go through the Bin and leave no traces of it. A snapshot contains personal data until it expires or is permanently deleted.

**Configuration** (Admin only, in the same page): custom objects, fields (standard and object), calculated fields, validation rules, Actions, object views and relations.
- **Deleting** an object or a field does not delete the data: records stay in the table and the values of a deleted field leave the records until restore.
- **Restore** brings the item back as it was, with the values. Items of a deleted object follow the object: they are restored together with it and do not appear alone.
- If the **Developer Name** (or the rule's name) has been reused, the restore asks for a **new name** and retries with that.
- Views of Companies and Contacts do not go through the Bin.

After 15 days a daily job deletes everything permanently. The purge runs in the worker (`ANTICRM_WORKER_ENABLED`).

### Administration › Enrichment

Admin only. On this page **thresholds and limits** are saved together. **Activity scheduling** opens from the main menu, under *Activities*.

- **LinkedIn session**: it is not set here. Each user puts their **own** `li_at` cookie in the *Setup › LinkedIn* page (encrypted in the database). The cookie is not shared with other users, administrator included. Automated access is against LinkedIn's terms of use and can lead to the account being restricted. If LinkedIn renews the cookie during jobs, the new value is saved automatically (encrypted) and the page shows the update date and, if known, the expiry.
- **Limits**: **Total workers** (1 to 64) to process more companies or processes in parallel; additional per-resource limits — SMTP checks, websites and web searches, AI requests — avoid saturating external services. For LinkedIn there is a **daily budget per account**: items per day (`LINKEDIN_DAILY_LIMIT`, 100 by default), searches per day (100) and profiles read per day (250), with today's usage per user. There is also an **hourly cap per account**: searches per hour (10) and profiles per hour (20), 0 = no cap, with the current hour's usage. When the cap is reached the job pauses and resumes by itself the next hour; "Find contacts Light" starts only if its maximum cost fits in the remainder of the hour. Each account processes one item at a time, with 5–10 seconds between requests and an additional cooldown of 3–6 seconds; different accounts work in parallel. LinkedIn responses stay cached (from 2 days for a profile to 90 for a company's identity) and profiles are searched first with the web engines, without using the cookie. After a LinkedIn block the account's jobs pause for an increasing time and resume by themselves; deleting a contact removes its profile from the cache immediately.
- **Email verification**: the option **Use public SOCKS5 proxies** periodically downloads and validates free proxies and rotates them when the application's IP is blocked. SMTP can use only SOCKS5; if the pool is empty the check falls back to a direct connection. The option is off by default.
- **Outlook delivery**: sets for how many minutes after each direct send to check for delivery-failure reports in the Inbox and in the sender's folders called *Errors*. The default is **60 minutes**, the allowed value goes from 1 to 1,440 minutes; monitoring reads the mailbox every 5 minutes and one last time at expiry. It requires the delegated permission `Mail.ReadWrite`, already used by the Outlook integration.
- **Auto-apply thresholds**: see the dedicated section above. "Classify company type", "Create Outlook drafts" and "Send email from Outlook" have no threshold: they write directly.
- **Main contact** and **Company type**: two switches (on by default) for the automatic queueing of "Guess email" and "Classify company type". To classify the existing data create a **schedule** on a "Company type empty" View.
- **Activity scheduling**: name, enrichment, reference View, every how many days (1–365), active/suspended; the list shows the last run. *Check Outlook delivery* uses a saved Activity view; other enrichments use Company or Contact views. The worker checks every 10 minutes and, when it is time, creates a job on the View's records (description "… (scheduled)"), visible in *Activities* like all the others. If the enrichment is not available (e.g. missing cookie), the activity is postponed.

### Settings

- **Change password**: change your own password (at least 12 characters).
- **Diagnostics**: the connection data in use and five on-demand tests. *Verify email* (SMTP probe up to `RCPT TO` without sending anything, shows each session with the proxy used and the use of Spamhaus, and records the detail in the System log); *Test the LinkedIn connection* (reads a check page: says whether the cookie is valid right now); *Test the model connection* (a minimal request to the provider, with the response time); *Test web search* (actually runs a search and says **which engine** answered, with the results); *Search the LinkedIn page* (same sequence as the enrichment on a company name typed there: status, page found with headquarters and confidence, discarded alternatives and search wordings tried).
- **Job engine**: start/stop status, queue, last heartbeat and anomalies detected by monitoring. An Admin can stop or restart the engine; queued jobs stay visible and the System log records the transition.
- **Language model**, **Web search**, **Email** (Admin only): three pages, one setting per row. Model (provider, Claude/OpenAI keys and models, compatible endpoint), search (address of the SearXNG instance), email (Resend key and sender). Values are stored in the database (secrets encrypted) and environment variables remain the starting point; emptying a field goes back to the environment value.
- **Office 365** (each user) and **Email templates**: linking of the Microsoft account, personal signature and templates; see *Email in Outlook: drafts and direct sending* and *Personal email templates*. The Admin configures the Outlook app in *Setup › Outlook / Office 365*.
- **LinkedIn**: the `li_at` cookie of **your own** LinkedIn account (from Chrome: developer tools › Application › Cookies › `linkedin.com`), saved encrypted and used by the LinkedIn enrichments you launch: profile search, import, employment check, company page and contacts. Each user, administrator included, must set their own cookie: without it enrichments do not start. Here the latest problem with your session also appears (e.g. expired cookie): you update the cookie and resume paused jobs from *Activities*. If instead LinkedIn limited requests (a temporary block), jobs stay paused for an increasing time (30 minutes, 2 hours, 8 hours, 24 hours) and resume by themselves: the pause reason says when.
- **SharePoint** (Admin only): every time the data changes it publishes an Excel sheet in the import file's format ("All companies", one row per Company with some fields of the main Contact) to a SharePoint library, **read-only**: AntiCRM is the source and changes made in the sheet are overwritten. A wizard guides you to enter the data of the app registered in Microsoft Entra ID (provided by IT), sign in with the Microsoft account, choose site, library and folder and use an existing sheet (accepted only if it has the expected format) or create a new one. Anomalies go to the **System log** (SharePoint category), to a banner for Admins with email, and to a warning for all users when the sheet is out of date. It requires Microsoft 365 with SharePoint Online; on-premises SharePoint Server is not supported. Status row and "Test now" in Diagnostics.
- **Appearance**: theme (light/dark) and font, saved on this device. Available fonts: Inter, Manrope, DM Sans, Plus Jakarta Sans, Work Sans, IBM Plex Sans, Source Sans 3, Nunito Sans, Figtree and the system font.

### Roles and permissions

| | User | Administrator |
|---|---|---|
| Companies and Contacts: see own, shared and "All users" records | yes (only visible ones) | all |
| Record sharing (*Share*) | only on own records | yes, on all |
| Owner assignment | no | yes |
| API keys (*Setup › API keys*) | no | yes |
| Qualification, export, history | yes (only visible records) | yes |
| Import (*Administration › Import*: menu **and** API restricted) | no | yes |
| Saved views | own (+ shared read-only) | own (+ shared read-only) |
| Enrichment and Proposals | launches jobs, accepts or rejects | launches jobs, accepts or rejects |
| Users, System log, Qualifications, Object Manager, External keys | no | yes |
| Danger Zone (backup, restore, reset) | no | yes |
| Thresholds, Limits, Public proxies for Email verification, Activity scheduling | no | yes |
| Settings › Language model, Web search, Email | no | yes |
| Account, LinkedIn and Diagnostics | own | own |
| The *Settings* menu | always-visible entries (Account, LinkedIn, Diagnostics, Appearance; the three configuration ones Admin only) | same |
| Roles (*Administration*: page and API restricted) | no | yes |
| Deleting Companies | no | yes |
| Deleting Contacts | yes, if you can edit the Company | yes |
| Bin: deleted records | only own, without Companies | all |
| Bin: deleted configuration (Object Manager) | no | yes |
| Activity list: jobs started by other users | no | yes (all) |

## Security

The defenses live in `src/AntiCrm.Api` (authentication in `Auth/`, antiforgery in `Infrastructure/Http.cs`).

### Authentication

- **ASP.NET Core Identity** with the `anticrm.auth` cookie: `HttpOnly`, `SameSite=Strict`, `Secure` in production (TLS is terminated by the reverse proxy), 8-hour sliding expiry without "remember me" (session cookie); with "remember me" the cookie is persistent and the ticket lasts 14 days, kept across Identity renewals. Persistence is an explicit user choice, off by default.
- **Password**: minimum 12 characters, no composition rules; **lockout** after 5 failed attempts for 15 minutes; the security stamp is re-validated every minute, so a deactivated user is signed out immediately.
- **Rate limiting**: 10 attempts per minute per IP on `login`, `forgot-password` and `reset-password` (429 beyond; adjustable with `ANTICRM_LOGIN_RATE_LIMIT`).
- **Global API limit**: requests are limited to 120 per minute per **authenticated user** (per IP if anonymous; behind the reverse proxy the IP is shared, so the anonymous budget is global) — adjustable with `ANTICRM_API_RATE_LIMIT`. Users with the **Admin** role are exempt from the global limit; the specific login/reset limits stay active. Rejected requests of an authenticated user end up in the technical log.
- **Password reset**: a single-use 1-hour token sent by email; the `forgot-password` response is identical whether the address exists or not (no user enumeration).
- **Security events** (login succeeded/failed/locked, logout, password reset or changed) go to the **System log** with the IP address.
- **Bootstrap**: at first start, if no Admin exists, one is created from `ADMIN_EMAIL` / `ADMIN_PASSWORD`.

### Authorization

- Every API group requires a valid session; administration areas (`/api/admin/*`, import, record deletion) require the **Admin** role. The full matrix is in [Roles and permissions](#roles-and-permissions).
- The API answers `401`/`403` in JSON (never a redirect): the only exception to the protected groups is the public surface below.

### CSRF

- A middleware validates the antiforgery token in the `X-XSRF-TOKEN` header (issued by `GET /api/auth/csrf`) on **every** request that modifies data under `/api`; `GET`s do not require it. The cookie is `SameSite=Strict`.
- CORS is not configured: the API is meant for the same origin (the app) and for server-to-server integrations that behave like a user.

### Public surface (outside the session)

| Routes | Purpose | Own defenses |
|---|---|---|
| `GET /api/health` | container health check | exposes nothing |
| `GET /api/i18n` | translations for site and app | UI strings only, no data |
| `GET /api/auth/csrf`, `POST /api/auth/login` | sign-in | rate limit, lockout, non-revealing response, log |
| `POST /api/auth/forgot-password`, `/reset-password` | password recovery | rate limit, single-use token, identical response |
| `GET /api/beta/sfida`, `POST /api/beta` | beta sign-up | signed challenge, honeypot field, per-IP frequency caps, max body 8 KB, does not reveal whether the email is already subscribed |
| `POST /api/public/moduli-web/{slug}/submit`, `POST /api/public/consensi` | web forms and consents | optional consent active only after confirmation from the email (double opt-in); no token in the public response; per-IP rate limit |
| Entra OAuth callback (SharePoint) | "Sign in with Microsoft" | PKCE + state validation |
| `/`, `/app/…` (static) | public site and app | no data without a session; `/app` is `noindex` |

### Critical operations

- **Querypad** (raw SQL): Admin only; **read-only** connection (`PRAGMA query_only`), a single `SELECT`/`WITH` query, limits of 16 KB of text, 500 rows and 15 seconds.
- **Danger Zone** (backup, restore, reset): Admin only; written confirmation, automatic backup before the operation, refused if jobs are running.
- **Secrets**: application settings (provider keys, SharePoint secret, per-user LinkedIn cookie) are stored in the database **encrypted** with Data Protection; the keys live on the persistent volume (`ANTICRM_DATA_PROTECTION_PATH`), so sessions survive restarts and deployments.
- **Import**: Admin only, limited file size (`ANTICRM_IMPORT_MAX_MB`, default 25).

### Audit

- **System log** (Admin only): security events and administration operations, filterable and searchable.
- **Per-field history** on every record: who, when, from what to what.

### Known limits

- The API limit partitions by authenticated user; for anonymous requests the IP is shared behind the proxy (X-Forwarded-For deliberately not trusted), so the anonymous budget is global to the whole site.
- No MFA and no CORS: the interface uses cookies and CSRF, while server-to-server integrations use Bearer keys on `/api/v1`.

## Deployment notes

- One container; TLS is at the reverse proxy and the `anticrm.auth` and `anticrm.af` cookies are `Secure` in production. From outside only `X-Forwarded-Proto` is trusted; `X-Forwarded-For` is not used (it could forge the IP in the rate limit).
- Data, keys and uploads live in the `anticrm-data` volume.
- Only **start-up** settings stay in `.env` (see `.env.example`): database path, Data Protection keys, public URL, first administrator, maximum import file size. Everything else — **language model** (Claude/OpenAI keys and models and compatible endpoints), **web search** (SearXNG) and **email** (Resend key and sender) — is set in the pages *Settings › Language model*, *Web search* and *Email* (Admin only), with values saved in the database and secrets encrypted. Environment variables remain the starting value. Connections are checked from *Settings › Diagnostics*, which shows the data in use. For LinkedIn enrichment each user sets their own `li_at` cookie in the *Setup › LinkedIn* page; there is no shared cookie.

### WhatsApp bridge (optional)

The assistant on WhatsApp requires the `whatsapp-baileys` service, which does not start with a normal `docker compose up`. To enable it:

1. In `.env` set `WHATSAPP_BRIDGE_SECRET` and `WHATSAPP_AUTH_KEY` (two distinct values from `openssl rand -hex 32`) and, optionally, `WHATSAPP_PHONE_NUMBER`. Keep `WHATSAPP_AUTH_KEY` in your backups: without it a new QR scan is needed.
2. Configure the shared AI spending limit, then set `WHATSAPP_AI_BUDGET_CONFIRMED=true`. Until you do, the assistant answers that it is suspended.
3. Start with `docker compose --profile whatsapp up -d --build`. The bridge exposes no ports: the API reaches it on the Compose network.
4. From **Setup › WhatsApp** (Admin) scan the QR code with the phone of the dedicated number.

The `whatsapp-auth` volume contains the encrypted credentials and must be included in backups. Service details in [services/whatsapp-baileys/README.md](../services/whatsapp-baileys/README.md). The bridge is unofficial and violates WhatsApp's terms of service: use it at your own risk.

## Backup

```bash
sqlite3 data/anticrm.db "VACUUM INTO 'data/backup-$(date +%Y%m%d).db'"
```
