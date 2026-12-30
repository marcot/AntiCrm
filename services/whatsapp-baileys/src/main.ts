import { createServer } from 'node:http'
import { timingSafeEqual } from 'node:crypto'
import QRCode from 'qrcode'
import makeWASocket, { DisconnectReason, type WAMessage } from '@whiskeysockets/baileys'
import pino from 'pino'
import { AuthStore } from './auth-store.js'

const secret = process.env.WHATSAPP_BRIDGE_SECRET
const authKey = process.env.WHATSAPP_AUTH_KEY
const api = process.env.ANTICRM_API_URL
if (!secret || secret.length < 32 || !authKey || !api) throw new Error('WHATSAPP_BRIDGE_SECRET, WHATSAPP_AUTH_KEY and ANTICRM_API_URL are required')
const bridgeSecret: string = secret
const apiUrl: string = api.replace(/\/$/, '')
const store = new AuthStore(process.env.WHATSAPP_AUTH_DB ?? '/data/auth.db', authKey)
const logger = pino({ level: process.env.LOG_LEVEL ?? 'info', redact: ['req.headers.x-bridge-token'] })
let socket: ReturnType<typeof makeWASocket> | undefined
let connected = false
let qr: string | null = null
let reconnectTimer: NodeJS.Timeout | undefined

function phoneNumber(): string | null {
  const configured = process.env.WHATSAPP_PHONE_NUMBER?.replace(/[^0-9]/g, '')
  if (configured) return configured
  const jid = socket?.user?.id
  if (!jid?.endsWith('@s.whatsapp.net')) return null
  const number = jid.split('@')[0]?.split(':')[0]
  return number && /^[0-9]{6,15}$/.test(number) ? number : null
}

async function notifyState(): Promise<void> {
  try {
    await fetch(`${apiUrl}/api/internal/whatsapp/state`, {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Bridge-Token': bridgeSecret },
      body: JSON.stringify({ connected, qr }), signal: AbortSignal.timeout(10_000),
    })
  } catch (error) { logger.warn({ error }, 'Could not report connection state') }
}

async function connect(): Promise<void> {
  const state = store.state()
  socket = makeWASocket({ auth: state, logger: pino({ level: process.env.BAILEYS_LOG_LEVEL ?? 'warn' }), syncFullHistory: false, markOnlineOnConnect: false })
  const active = socket
  active.ev.on('creds.update', () => store.saveCreds(state.creds))
  active.ev.on('connection.update', update => {
    if (active !== socket) return
    // Solo eventi di stato: mai il contenuto del QR, dei messaggi o delle credenziali.
    if (update.qr) logger.info('QR generated')
    if (update.connection) logger.info({ connection: update.connection }, 'WhatsApp connection state')
    if (update.qr) {
      void QRCode.toString(update.qr, { type: 'svg', margin: 1 }).then(svg => {
        if (active !== socket) return
        qr = `data:image/svg+xml,${encodeURIComponent(svg)}`
        void notifyState()
      }).catch(error => logger.error({ error }, 'QR generation failed'))
    }
    if (update.connection === 'open') { connected = true; qr = null; void notifyState() }
    if (update.connection === 'close') {
      connected = false; qr = null; void notifyState()
      const code = (update.lastDisconnect?.error as { output?: { statusCode?: number } } | undefined)?.output?.statusCode
      logger.warn({ statusCode: code, reason: code === undefined ? undefined : DisconnectReason[code] }, 'WhatsApp connection closed')
      if (code === DisconnectReason.loggedOut) { logger.error('WhatsApp logged out; a new QR pairing is required'); store.clear() }
      if (!reconnectTimer) reconnectTimer = setTimeout(() => { reconnectTimer = undefined; void connect().catch(error => logger.error({ error }, 'Reconnect failed')) }, 3000)
    }
  })
  active.ev.on('messages.upsert', ({ type, messages }) => {
    if (type !== 'notify') return
    for (const message of messages) void handleMessage(message).catch(error => logger.error({ error }, 'Inbound message failed'))
  })
}

function isDirectChat(jid: string): boolean { return jid.endsWith('@s.whatsapp.net') || jid.endsWith('@lid') }

async function handleMessage(message: WAMessage): Promise<void> {
  const from = message.key.remoteJid
  const messageId = message.key.id
  if (!from || !messageId || message.key.fromMe) return
  // Chat individuali: numero di telefono (@s.whatsapp.net) o identificativo LID (@lid, usato da Baileys 7). Gruppi, broadcast e canali sono esclusi.
  if (!isDirectChat(from)) { logger.info({ server: from.split('@')[1] }, 'Ignored message: not a direct chat'); return }
  const text = message.message?.conversation ?? message.message?.extendedTextMessage?.text
  if (!text?.trim() || text.length > 4000) { logger.info({ types: Object.keys(message.message ?? {}) }, 'Ignored message: no usable text'); return }
  logger.info({ server: from.split('@')[1] }, 'Inbound message forwarded to AntiCrm')
  const response = await fetch(`${apiUrl}/api/internal/whatsapp/messages`, {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Bridge-Token': bridgeSecret },
    body: JSON.stringify({ messageId, from, text: text.trim() }), signal: AbortSignal.timeout(120_000),
  })
  if (!response.ok) throw new Error(`AntiCrm bridge returned ${response.status}`)
  const body = await response.json() as { reply?: string }
  if (body.reply?.trim()) await socket?.sendMessage(from, { text: body.reply })
}

const server = createServer(async (req, res) => {
  const provided = req.headers['x-bridge-token']
  const a = Buffer.from(typeof provided === 'string' ? provided : '')
  const b = Buffer.from(bridgeSecret)
  if (a.length !== b.length || !timingSafeEqual(a, b)) { res.writeHead(401).end(); return }
  if (req.method === 'GET' && req.url === '/status') {
    res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }).end(JSON.stringify({ connected, qr, phoneNumber: phoneNumber() }))
    return
  }
  if (req.method === 'POST' && req.url === '/send') {
    try {
      let body = ''
      for await (const chunk of req) {
        body += chunk
        if (body.length > 16_384) throw new Error('Payload too large')
      }
      const { to, text } = JSON.parse(body) as { to?: string, text?: string }
      if (!to || !isDirectChat(to) || !text?.trim() || text.length > 4000 || !connected || !socket) throw new Error('Invalid message or disconnected')
      await socket.sendMessage(to, { text })
      res.writeHead(200, { 'Content-Type': 'application/json' }).end('{}')
    } catch { res.writeHead(400).end() }
    return
  }
  if (req.method === 'POST' && req.url === '/logout') {
    try {
      await socket?.logout()
      store.clear()
      connected = false
      qr = null
      void notifyState()
      res.writeHead(204).end()
    } catch { res.writeHead(502).end() }
    return
  }
  res.writeHead(404).end()
})
server.listen(Number(process.env.WHATSAPP_BRIDGE_PORT ?? 3210), '0.0.0.0')
function beginConnection(): void {
  void connect().catch(error => {
    logger.error({ error }, 'WhatsApp connection failed')
    if (!reconnectTimer) reconnectTimer = setTimeout(() => { reconnectTimer = undefined; beginConnection() }, 5000)
  })
}
beginConnection()
