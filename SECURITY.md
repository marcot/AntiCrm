# Security policy

## Reporting a vulnerability

Please **do not open a public issue** for security problems. Report them privately through GitHub's
[private vulnerability reporting](https://github.com/marcot/AntiCrm/security/advisories/new) (Security tab › Report a vulnerability).

Include what you found, how to reproduce it, and the version or commit you tested. You should get an answer within a
few working days. This is a small project maintained by one person, so there is no bug bounty and no guaranteed fix time,
but valid reports are taken seriously and credited if you wish.

## Scope

In scope: the API (`src/AntiCrm.Api`), the web app (`src/AntiCrm.Web`), the public site (`src/AntiCrm.Site`), the WhatsApp
bridge (`services/whatsapp-baileys`) and the Docker setup in this repository.

Out of scope: vulnerabilities in third-party dependencies with no demonstrated impact here (report those upstream),
and issues that require an already-compromised administrator account.

## Deploying safely

- Set a strong `ADMIN_PASSWORD` and change it after the first login; do not reuse the example values.
- Keep `.env`, the SQLite database and the `data/keys` folder (ASP.NET Data Protection keys) out of version control and backed up privately.
- Serve the app over HTTPS behind a reverse proxy.
- The WhatsApp bridge and the LinkedIn/SMTP enrichments rely on unofficial or sensitive access: read the "Responsible use" section of the README first.
