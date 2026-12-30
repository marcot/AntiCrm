import {
  BookOpen,
  BrainCircuit,
  Building2,
  CalendarClock,
  FileUp,
  Trash2,
  House,
  LayoutGrid,
  LayoutDashboard,
  Globe,
  FileSpreadsheet,
  Mail,
  UserPlus,
  KeyRound,
  ListChecks,
  Palette,
  Database,
  Boxes,
  ChartColumnIncreasing,
  SlidersHorizontal,
  ScrollText,
  Sparkles,
  TriangleAlert,
  UserCog,
  Ban,
  UserCheck,
  Users,
  Activity,
  Languages,
  History,
  ShieldCheck,
  Workflow,
  Rss,
  Link2,
  Share2,
  Replace,
} from 'lucide-react'
import { type SidebarData } from '../types'

export const sidebarData: SidebarData = {
  navGroups: [
    {
      title: 'Generale',
      titleKey: 'nav.general',
      items: [
        { title: 'Home', titleKey: 'nav.home', url: '/', icon: House },
        {
          title: 'Aziende',
          titleKey: 'nav.companies',
          url: '/companies',
          icon: Building2,
        },
        {
          title: 'Contatti',
          titleKey: 'nav.contacts',
          url: '/contacts',
          icon: Users,
        },
        {
          title: 'Feed',
          titleKey: 'nav.feed',
          url: '/feed',
          icon: Rss,
        },
        {
          title: 'Assistente AI',
          titleKey: 'nav.assistente',
          url: '/assistente',
          icon: Sparkles,
        },
        {
          title: 'Cestino',
          titleKey: 'objectManager.cestino',
          url: '/cestino',
          icon: Trash2,
        },
      ],
    },
    // Subito dopo «Generale»: la sezione dinamica «Oggetti» (app-sidebar.tsx) si inserisce dopo «Generale».
    {
      title: 'Report',
      titleKey: 'nav.reports',
      items: [
        {
          title: 'Report',
          titleKey: 'nav.report',
          url: '/report',
          icon: ChartColumnIncreasing,
        },
        {
          title: 'Dashboard',
          titleKey: 'nav.dashboard',
          url: '/dashboard',
          icon: LayoutDashboard,
        },
      ],
    },
    {
      title: 'Jobs',
      titleKey: 'nav.enrichment',
      items: [
        {
          title: 'Jobs',
          titleKey: 'nav.activities',
          url: '/jobs',
          icon: Activity,
        },
        {
          title: 'Pianificazione Jobs',
          titleKey: 'nav.activityPlanning',
          url: '/jobplanning',
          icon: CalendarClock,
          soloAdmin: true,
        },
        {
          title: 'Proposte',
          titleKey: 'nav.suggestions',
          url: '/suggestions',
          icon: Sparkles,
        },
        {
          title: 'Lista di esclusione',
          titleKey: 'nav.suppressionList',
          url: '/black-list',
          icon: Ban,
        },
      ],
    },
    {
      title: 'Aiuto',
      titleKey: 'nav.help',
      items: [
        {
          title: 'Guida alle funzioni',
          titleKey: 'nav.guide',
          url: '/guide',
          icon: BookOpen,
        },
      ],
    },
  ],
}

/** Barra laterale dell'area di setup: amministrazione (solo admin) e impostazioni. */
export const setupData: SidebarData = {
  navGroups: [
    {
      title: 'Amministrazione',
      titleKey: 'nav.administration',
      items: [
        {
          title: 'Utenti',
          titleKey: 'nav.users',
          url: '/setup/users',
          icon: UserCog,
        },
        {
          title: 'Object Manager',
          titleKey: 'nav.objectManager',
          url: '/setup/object-manager',
          icon: LayoutGrid,
        },
        {
          title: 'Regole di validazione',
          url: '/setup/validation-rules',
          icon: ShieldCheck,
        },
        {
          title: 'Actions sui record',
          url: '/setup/actions',
          icon: Workflow,
        },
        {
          title: 'Aggiornamento massivo',
          url: '/setup/aggiornamento-massivo',
          icon: Replace,
        },
        {
          title: 'Query rapide',
          titleKey: 'nav.queryPad',
          url: '/setup/querypad',
          icon: Database,
        },
        {
          title: 'Log di sistema',
          titleKey: 'nav.systemLogs',
          url: '/setup/system-logs',
          icon: ScrollText,
        },
        {
          title: 'Lead Scoring',
          url: '/setup/lead',
          icon: ChartColumnIncreasing,
        },
        { title: 'Moduli web', url: '/setup/moduli-web', icon: Globe },
        {
          title: 'Chiavi esterne',
          titleKey: 'nav.externalKeys',
          url: '/setup/external-keys',
          icon: KeyRound,
        },
        {
          title: 'Chiavi API',
          titleKey: 'nav.apiKeys',
          url: '/setup/api-keys',
          icon: KeyRound,
        },
        {
          title: 'Server MCP',
          titleKey: 'nav.mcpKeys',
          url: '/setup/mcp-keys',
          icon: KeyRound,
        },
        {
          title: 'Import',
          titleKey: 'nav.import',
          url: '/setup/import',
          icon: FileUp,
        },
        {
          title: 'Danger Zone',
          titleKey: 'nav.danger',
          url: '/setup/danger',
          icon: TriangleAlert,
        },
        {
          title: 'Traduzioni',
          titleKey: 'nav.translations',
          url: '/setup/translations',
          icon: Languages,
        },
      ],
    },
    {
      title: 'Dati raccolti',
      titleKey: 'nav.collectedData',
      items: [
        {
          title: 'Iscritti beta',
          titleKey: 'nav.betaSignups',
          url: '/setup/beta',
          icon: UserPlus,
        },
        { title: 'Consensi', url: '/setup/privacy-settings', icon: UserCheck },
      ],
    },
    {
      title: 'Impostazioni',
      titleKey: 'nav.settings',
      items: [
        {
          title: 'Qualifiche',
          titleKey: 'nav.qualifications',
          url: '/setup/qualifications',
          icon: ListChecks,
        },
        {
          title: 'Arricchimenti',
          titleKey: 'nav.enrichments',
          url: '/setup/enrichments',
          icon: SlidersHorizontal,
        },
        {
          title: 'Ruoli',
          titleKey: 'nav.roles',
          url: '/setup/roles',
          icon: UserCheck,
        },
        {
          title: 'Record recenti',
          titleKey: 'nav.recentViews',
          url: '/setup/recent-views',
          icon: History,
        },
        {
          title: 'Diagnostica',
          titleKey: 'nav.diagnostics',
          url: '/setup/diagnostics',
          icon: Activity,
        },
        {
          title: 'Modello AI',
          titleKey: 'nav.aiModel',
          url: '/setup/model',
          icon: BrainCircuit,
          soloAdmin: true,
        },
        {
          title: 'Ricerca web',
          titleKey: 'nav.webSearch',
          url: '/setup/web-search',
          icon: Globe,
          soloAdmin: true,
        },
        {
          title: 'Email',
          titleKey: 'nav.email',
          url: '/setup/email',
          icon: Mail,
          soloAdmin: true,
        },
        {
          title: 'WhatsApp',
          titleKey: 'nav.whatsapp',
          url: '/setup/whatsapp',
          icon: Link2,
          soloAdmin: true,
        },
        {
          title: 'SharePoint',
          titleKey: 'nav.sharepoint',
          url: '/setup/sharepoint',
          icon: FileSpreadsheet,
          soloAdmin: true,
        },
        {
          title: 'Outlook / Office 365',
          url: '/setup/office365',
          icon: Mail,
          soloAdmin: true,
        },
        {
          title: 'Odoo',
          titleKey: 'nav.odoo',
          url: '/setup/odoo',
          icon: Boxes,
          soloAdmin: true,
        },
        {
          title: 'Conservazione',
          url: '/setup/conservazione',
          icon: CalendarClock,
        },
      ],
    },
  ],
}

/** Barra laterale dell'area «Impostazioni utente»: sezioni personali, accessibili a ogni utente. */
export const userSettingsData: SidebarData = {
  navGroups: [
    {
      title: 'Impostazioni utente',
      titleKey: 'userSettings.title',
      items: [
        {
          title: 'Cambia password',
          titleKey: 'userSettings.passwordTitle',
          url: '/impostazioni-utente/password',
          icon: KeyRound,
        },
        {
          title: 'Sessione LinkedIn',
          titleKey: 'userSettings.linkedinTitle',
          url: '/impostazioni-utente/linkedin',
          icon: Link2,
        },
        {
          title: 'Integrazione Odoo',
          titleKey: 'userSettings.odooTitle',
          url: '/impostazioni-utente/odoo',
          icon: Boxes,
        },
        {
          title: 'Office 365',
          url: '/impostazioni-utente/office365',
          icon: Mail,
        },
        {
          title: 'WhatsApp',
          url: '/impostazioni-utente/whatsapp',
          icon: Link2,
        },
        {
          title: 'Template email',
          url: '/impostazioni-utente/email-templates',
          icon: Mail,
        },
        {
          title: 'Condivisione',
          titleKey: 'nav.sharing',
          url: '/impostazioni-utente/condivisione',
          icon: Share2,
        },
        {
          title: 'Aspetto',
          titleKey: 'nav.appearance',
          url: '/impostazioni-utente/aspetto',
          icon: Palette,
        },
      ],
    },
  ],
}
