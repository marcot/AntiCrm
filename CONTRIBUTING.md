# Contributing

Thanks for your interest. AntiCrm is released under the Functional Source License (see `LICENSE`) and is maintained by a
single person, so contributions are welcome but reviewed on a best-effort basis.

- **Bugs and ideas**: open an issue with steps to reproduce or a short description of the use case.
- **Pull requests**: please open an issue first for anything larger than a small fix, so we can agree on the direction.
- **Security problems**: do not use issues, see `SECURITY.md`.

## Development

See "Run from source" in the README. Before sending a change:

```bash
dotnet test                                  # API and enrichment tests
cd src/AntiCrm.Web && npm ci && npx tsc -b   # type check the web app
```

Conventions: keep user-facing strings translatable (Italian and English), add a test for behaviour changes, and never
commit real personal data, credentials or `.env` files. Test fixtures must use fictitious data only.

By contributing you agree that your contribution is licensed under the same terms as the project.
