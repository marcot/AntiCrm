# Baileys WhatsApp bridge

Optional Node.js 22 service that connects **a dedicated number to the AntiCrm assistant** through WhatsApp Web. Baileys is not an official Meta integration: the number can be restricted or disconnected, and continuity is not guaranteed. It is unofficial and violates WhatsApp's terms of service: use it at your own risk and only with a dedicated number.

## Configuration

In the `.env` at the repository root set:

- `WHATSAPP_BRIDGE_SECRET`: secret shared with the AntiCrm API, at least 32 random characters.
- `WHATSAPP_AUTH_KEY`: 32 random bytes in hexadecimal (64 characters), used to encrypt credentials and Signal keys in the `whatsapp-auth` volume. Keep it in your backups too; losing it requires scanning the QR code again.
- `WHATSAPP_PHONE_NUMBER`: the service number with international prefix, optional. If missing, the bridge tries to derive it from the WhatsApp account after linking. Set it if the WhatsApp identifier does not contain the number.

Generate two independent values with `openssl rand -hex 32`. Start the profile with `docker compose --profile whatsapp up -d --build`. The service exposes no ports outside: AntiCrm reaches it on the Compose network at `http://whatsapp-baileys:3210`.

## Linking and use

An administrator opens **Setup → WhatsApp**, reads the QR code and scans it from the WhatsApp app of the dedicated number using **Linked devices → Link a device**. Other users open the same page, generate a code and send `COLLEGA <code>` to the service number. From then on each sender is associated with their own AntiCrm account. Proposals are confirmed with `CONFERMA <id> <PIN>` after setting a six-digit PIN on the page.

The bridge uses `/status`, `/send` and `/logout` with `X-Bridge-Token`; it receives the replies from AntiCrm's internal API. The SQLite store is encrypted per value with AES-256-GCM and must persist in the volume. Do not copy volume files or secrets into logs. If WhatsApp revokes the session, the bridge goes back to requesting a QR code.
