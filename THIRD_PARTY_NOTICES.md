# Third-party notices

AntiCRM is licensed under the Functional Source License, Version 1.1, MIT Future License (see [`LICENSE`](LICENSE)). It includes or depends on the third-party software below, each under its own license. This list is not exhaustive: the full dependency trees are in `package-lock.json` files and the NuGet restore output.

## Code included in this repository

### shadcn-admin (front-end template)

`src/AntiCrm.Web` is a fork of [shadcn-admin](https://github.com/satnaing/shadcn-admin). The original license is kept in [`src/AntiCrm.Web/LICENSE`](src/AntiCrm.Web/LICENSE) and applies to the upstream code:

> MIT License
>
> Copyright (c) 2024 Sat Naing
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

shadcn/ui components (MIT) and the Lucide icons (ISC) are used through the same template.

### Fonts

IBM Plex Sans, served locally by the public site through `@fontsource/ibm-plex-sans`, is licensed under the SIL Open Font License 1.1. The web app loads its selectable typefaces (Inter, Manrope, DM Sans and others) from Google Fonts at runtime; they are open-licensed (SIL OFL 1.1 or Apache-2.0) and are not redistributed in this repository.

## Main runtime dependencies

### Back-end (.NET)

| Package | License |
|---|---|
| ASP.NET Core, Entity Framework Core, ASP.NET Core Identity | MIT |
| AngleSharp | MIT |
| Anthropic SDK (`Anthropic`) | MIT |
| ClosedXML | MIT |
| CsvHelper | MS-PL OR Apache-2.0 |
| CurlImpersonate.Http | MIT (it bundles [curl-impersonate](https://github.com/lwthiker/curl-impersonate), MIT, built on curl, BoringSSL and nghttp2 under their own permissive licenses) |
| DnsClient.NET | Apache-2.0 |
| DotNetEnv | MIT |
| ModelContextProtocol (C# SDK) | Apache-2.0 |
| Polly | BSD-3-Clause |
| Serilog | Apache-2.0 |

### Front-end and site (npm)

React, TanStack (Router, Query, Table), Radix UI, Tailwind CSS, Vite, Recharts, Zod, Zustand, react-hook-form, react-markdown, cmdk, sonner, date-fns, axios, Astro and most other packages are MIT-licensed; `lucide-react` is ISC; a few are Apache-2.0. `dompurify` is dual-licensed (MPL-2.0 OR Apache-2.0) and `@axe-core/playwright` (development only) is MPL-2.0.

### WhatsApp bridge (`services/whatsapp-baileys`)

| Package | License |
|---|---|
| `@whiskeysockets/baileys` | MIT |
| `pino`, `qrcode` | MIT |

Baileys is an unofficial reverse-engineered WhatsApp Web client, not affiliated with or endorsed by WhatsApp or Meta. Using it may violate WhatsApp's terms of service.

## Trademarks

LinkedIn, WhatsApp, Microsoft, Outlook, SharePoint, Odoo, Anthropic, Claude and OpenAI are trademarks of their respective owners. AntiCRM is not affiliated with or endorsed by them.
