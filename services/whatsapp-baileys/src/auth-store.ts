import { createCipheriv, createDecipheriv, randomBytes } from 'node:crypto'
import { DatabaseSync } from 'node:sqlite'
import { BufferJSON, initAuthCreds, type AuthenticationCreds, type AuthenticationState, type SignalDataSet, type SignalDataTypeMap } from '@whiskeysockets/baileys'

/** A durable Signal store. Values are encrypted separately so key updates remain atomic. */
export class AuthStore {
  private readonly db: DatabaseSync
  private readonly key: Buffer

  constructor(path: string, keyHex: string) {
    this.key = Buffer.from(keyHex, 'hex')
    if (this.key.length !== 32) throw new Error('WHATSAPP_AUTH_KEY must contain 32 random bytes encoded as hex')
    this.db = new DatabaseSync(path)
    this.db.exec('PRAGMA journal_mode = WAL')
    this.db.exec('PRAGMA synchronous = FULL')
    this.db.exec('CREATE TABLE IF NOT EXISTS auth (kind TEXT NOT NULL, id TEXT NOT NULL, value BLOB NOT NULL, PRIMARY KEY (kind, id))')
  }

  private seal(value: unknown): Buffer {
    const nonce = randomBytes(12)
    const cipher = createCipheriv('aes-256-gcm', this.key, nonce)
    const plaintext = Buffer.from(JSON.stringify(value, BufferJSON.replacer))
    return Buffer.concat([nonce, cipher.update(plaintext), cipher.final(), cipher.getAuthTag()])
  }

  private open(blob: Buffer): unknown {
    const nonce = blob.subarray(0, 12)
    const tag = blob.subarray(blob.length - 16)
    const decipher = createDecipheriv('aes-256-gcm', this.key, nonce)
    decipher.setAuthTag(tag)
    return JSON.parse(Buffer.concat([decipher.update(blob.subarray(12, -16)), decipher.final()]).toString(), BufferJSON.reviver)
  }

  private read(kind: string, id: string): unknown | undefined {
    const row = this.db.prepare('SELECT value FROM auth WHERE kind = ? AND id = ?').get(kind, id) as { value: Uint8Array } | undefined
    return row ? this.open(Buffer.from(row.value)) : undefined
  }

  private write(kind: string, id: string, value: unknown): void {
    if (value == null) this.db.prepare('DELETE FROM auth WHERE kind = ? AND id = ?').run(kind, id)
    else this.db.prepare('INSERT INTO auth(kind,id,value) VALUES(?,?,?) ON CONFLICT(kind,id) DO UPDATE SET value=excluded.value').run(kind, id, this.seal(value))
  }

  state(): AuthenticationState {
    const creds = (this.read('creds', 'main') as AuthenticationCreds | undefined) ?? initAuthCreds()
    return {
      creds,
      keys: {
        get: async <T extends keyof SignalDataTypeMap>(type: T, ids: string[]) => {
          const result: Record<string, SignalDataTypeMap[T]> = {}
          for (const id of ids) {
            const value = this.read(type, id) as SignalDataTypeMap[T] | undefined
            if (value !== undefined) result[id] = value
          }
          return result
        },
        set: async (data: SignalDataSet) => {
          this.db.exec('BEGIN IMMEDIATE')
          try {
            for (const [type, values] of Object.entries(data)) {
              if (!values) continue
              for (const [id, value] of Object.entries(values)) this.write(type, id, value)
            }
            this.db.exec('COMMIT')
          } catch (error) {
            this.db.exec('ROLLBACK')
            throw error
          }
        },
      },
    }
  }

  saveCreds(creds: AuthenticationCreds): void { this.write('creds', 'main', creds) }
  clear(): void { this.db.prepare('DELETE FROM auth').run() }
}
