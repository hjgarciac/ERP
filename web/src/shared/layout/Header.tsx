import { Building2, ChevronDown, CircleHelp, Languages, LogOut, Menu, Monitor, Moon, Search, Settings, Sun, UserRound } from 'lucide-react';
import { useNavigate } from '@tanstack/react-router';
import { useAuth } from 'react-oidc-context';
import { useTranslation } from 'react-i18next';
import { shell } from './ui-state';
import { useOrgSelection, setOrgSelection, placeholderCompanies } from './org';
import { userDisplay } from '@/shared/auth/claims';
import { useSwitchLanguage } from '@/shared/auth/profile';
import { signOut } from '@/shared/auth/session';
import { isSupportedLanguage, supportedLanguages } from '@/shared/i18n/languages';
import { setTheme, useTheme, type ThemePreference } from '@/shared/theme/theme';
import { shortcutLabels } from '@/shared/shortcuts/keys';
import { useIsMac } from '@/shared/shortcuts/context';
import { Button } from '@/shared/ui/button';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/shared/ui/dropdown-menu';
import { Kbd } from '@/shared/ui/misc';

export function Header({ sidebarExpanded }: { sidebarExpanded: boolean }) {
  const { t } = useTranslation();
  const isMac = useIsMac();
  const paletteKeys = shortcutLabels('mod+k', isMac)[0] ?? [];

  return (
    <header className="sticky top-0 z-20 flex h-14 min-w-0 items-center gap-1 border-b border-border bg-background/95 px-3 backdrop-blur sm:px-4">
      <Button
        variant="ghost"
        size="icon"
        aria-label={t('nav.toggleMenu')}
        aria-controls="app-sidebar"
        aria-expanded={sidebarExpanded}
        onClick={shell.toggleSidebar}
      >
        <Menu aria-hidden />
      </Button>

      <OrgSwitcher />

      {/* Solo icono en pantallas angostas; ancho fijo desde lg. Debe poder encogerse para no desbordar la cabecera. */}
      <Button
        variant="outline"
        className="ml-auto min-w-0 shrink justify-start gap-2 text-muted-foreground md:w-48 lg:w-64"
        onClick={shell.openPalette}
        aria-keyshortcuts={isMac ? 'Meta+K' : 'Control+K'}
      >
        <Search aria-hidden />
        <span className="hidden min-w-0 flex-1 truncate text-left md:inline">{t('palette.open')}</span>
        <span className="sr-only md:hidden">{t('palette.open')}</span>
        <span className="hidden gap-0.5 lg:flex" aria-hidden>
          {paletteKeys.map((k) => (
            <Kbd key={k}>{k}</Kbd>
          ))}
        </span>
      </Button>

      <LanguageMenu />
      <ThemeMenu />
      <Button variant="ghost" size="icon" aria-label={t('shortcuts.title')} aria-keyshortcuts="?" onClick={shell.openHelp}>
        <CircleHelp aria-hidden />
      </Button>
      <UserMenu />
    </header>
  );
}

/** Selector de empresa/sucursal. Placeholder: P-plataforma traerá las empresas y sucursales con alcance del usuario. */
function OrgSwitcher() {
  const { t } = useTranslation();
  const selection = useOrgSelection();
  const company = placeholderCompanies.find((c) => c.id === selection.companyId) ?? placeholderCompanies[0]!;
  const branch = company.branches.find((b) => b.id === selection.branchId) ?? company.branches[0]!;
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="min-w-0 shrink gap-2 px-2" aria-label={t('org.switcherLabel', { company: t(company.labelKey), branch: t(branch.labelKey) })}>
          <Building2 aria-hidden />
          <span className="min-w-0 truncate text-left">
            <span className="font-medium">{t(company.labelKey)}</span>
            <span className="hidden text-muted-foreground md:inline"> · {t(branch.labelKey)}</span>
          </span>
          <ChevronDown className="opacity-60" aria-hidden />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start" className="w-72">
        <DropdownMenuLabel>{t('org.branch')}</DropdownMenuLabel>
        {placeholderCompanies.map((c) => (
          <DropdownMenuRadioGroup
            key={c.id}
            value={selection.companyId === c.id ? selection.branchId : ''}
            onValueChange={(branchId) => setOrgSelection({ companyId: c.id, branchId })}
          >
            <DropdownMenuLabel className="pt-2 text-foreground">{t(c.labelKey)}</DropdownMenuLabel>
            {c.branches.map((b) => (
              <DropdownMenuRadioItem key={b.id} value={b.id}>
                {t(b.labelKey)}
              </DropdownMenuRadioItem>
            ))}
          </DropdownMenuRadioGroup>
        ))}
        <DropdownMenuSeparator />
        <p className="px-2 py-1.5 text-xs text-muted-foreground">{t('org.placeholderNote')}</p>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

export function LanguageMenu() {
  const { t, i18n } = useTranslation();
  const switchLanguage = useSwitchLanguage();
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={t('language.change')}>
          <Languages aria-hidden />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuLabel>{t('language.label')}</DropdownMenuLabel>
        <DropdownMenuRadioGroup
          value={i18n.language}
          onValueChange={(code) => {
            if (isSupportedLanguage(code)) switchLanguage(code);
          }}
        >
          {supportedLanguages.map((l) => (
            <DropdownMenuRadioItem key={l.code} value={l.code} lang={l.code}>
              {l.nativeName}
            </DropdownMenuRadioItem>
          ))}
        </DropdownMenuRadioGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

const themeIcons = { light: Sun, dark: Moon, system: Monitor } as const;

export function ThemeMenu() {
  const { t } = useTranslation();
  const theme = useTheme();
  const Icon = themeIcons[theme];
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={t('theme.change', { current: t(`theme.${theme}`) })}>
          <Icon aria-hidden />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuLabel>{t('theme.label')}</DropdownMenuLabel>
        <DropdownMenuRadioGroup value={theme} onValueChange={(v) => setTheme(v as ThemePreference)}>
          {(['light', 'dark', 'system'] as const).map((value) => {
            const ItemIcon = themeIcons[value];
            return (
              <DropdownMenuRadioItem key={value} value={value}>
                <ItemIcon aria-hidden />
                {t(`theme.${value}`)}
              </DropdownMenuRadioItem>
            );
          })}
        </DropdownMenuRadioGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

function UserMenu() {
  const { t } = useTranslation();
  const auth = useAuth();
  const navigate = useNavigate();
  const user = userDisplay(auth.user);
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="gap-2 px-1.5" aria-label={t('user.menu', { name: user.name })}>
          <span
            className="inline-flex size-7 items-center justify-center rounded-full bg-primary text-xs font-semibold text-primary-foreground"
            aria-hidden
          >
            {user.initials}
          </span>
          <span className="hidden max-w-40 truncate text-sm xl:inline" data-testid="user-name">
            {user.name}
          </span>
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-64">
        <div className="px-2 py-2">
          <p className="truncate text-sm font-medium">{user.name}</p>
          {user.email ? <p className="truncate text-xs text-muted-foreground">{user.email}</p> : null}
        </div>
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => void navigate({ to: '/account/profile' })}>
          <UserRound aria-hidden />
          {t('nav.profile')}
        </DropdownMenuItem>
        <DropdownMenuItem onSelect={() => void navigate({ to: '/settings' })}>
          <Settings aria-hidden />
          {t('nav.settings')}
        </DropdownMenuItem>
        <DropdownMenuItem onSelect={shell.openHelp}>
          <CircleHelp aria-hidden />
          {t('shortcuts.title')}
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => void signOut()}>
          <LogOut aria-hidden />
          {t('auth.signOut')}
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
