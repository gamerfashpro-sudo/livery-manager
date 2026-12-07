// Настройки: папки Community, язык, кэш изображений.
import { useEffect, useId, useRef, useState } from 'react';
import { AlertCircle, Check, Download, ExternalLink, FolderOpen, Loader2, LogIn, MonitorSmartphone, ScanSearch, Trash2, X } from 'lucide-react';
import { request, send } from '../bridge/bridge';
import type { AccountStatus, ArchivesStatus, PtpStatus, ShortcutStatus, Sim } from '../bridge/types';
import { useI18n, type Lang } from '../i18n';
import { useSettings } from '../state/settings';
import { useToast } from '../state/toast';
import { Button, ErrorState, Segmented } from '../components/ui';

export function Settings() {
  const { t, lang, setLang, fmtBytes } = useI18n();
  const st = useSettings();
  const toast = useToast();
  const [detecting, setDetecting] = useState(false);
  const [clearing, setClearing] = useState(false);

  if (!st.settings) {
    return (
      <div className="content">
        <h1 className="page-title">{t('set.title')}</h1>
        {st.loadError
          ? (
            <div className="screen--center page-empty">
              <ErrorState
                title={t('set.errorTitle')} text={t('set.errorText')} detail={st.loadError}
                action={<Button variant="primary" onClick={st.reload}>{t('error.retry')}</Button>}
              />
            </div>
          )
          : <div className="set-skeleton skeleton" aria-busy role="status"><span className="visually-hidden">{t('set.loading')}</span></div>}
      </div>
    );
  }
  const s = st.settings;

  const detect = async () => {
    setDetecting(true);
    try {
      const found = await st.detect();
      toast(found.length
        ? { kind: 'success', title: t('set.detectFound'), text: found.map((f) => (f === 'MSFS2024' ? 'MSFS 2024' : 'MSFS 2020')).join(', ') }
        : { kind: 'error', title: t('set.detectNone'), text: t('set.detectNoneText') });
    } catch (e) {
      toast({ kind: 'error', title: t('set.detectNone'), text: e instanceof Error ? e.message : String(e) });
    } finally { setDetecting(false); }
  };

  const clearCache = async () => {
    const before = s.imageCacheBytes;
    setClearing(true);
    try {
      await st.clearImageCache();
      toast({ kind: 'success', title: t('set.cacheCleared'), text: t('set.cacheFreed', { size: fmtBytes(before) }) });
    } catch (e) {
      toast({ kind: 'error', title: t('set.cacheFailed'), text: e instanceof Error ? e.message : String(e) });
    } finally { setClearing(false); }
  };

  return (
    <div className="content">
      <header className="page-head">
        <h1 className="page-title">{t('set.title')}</h1>
      </header>

      <div className="set">
        <section className="set__card glass" aria-labelledby="set-paths">
          <div className="set__head">
            <div>
              <h2 id="set-paths" className="set__h">{t('set.paths')}</h2>
              <p className="set__hint">{t('set.pathsHint')}</p>
            </div>
            <Button variant="glass" icon={detecting ? <Loader2 size={16} className="spin" /> : <ScanSearch size={16} />} disabled={detecting} onClick={detect}>
              {t('set.detect')}
            </Button>
          </div>
          <PathField sim="MSFS2024" required value={s.community2024} />
          <PathField sim="MSFS2020" value={s.community2020} />
          {s.community2024 && s.community2020 && (
            <div className="set__row set__row--sub">
              <div>
                <h3 id="set-pref" className="set__h set__h--sub">{t('set.preferred')}</h3>
                <p className="set__hint">{t('set.preferredHint')}</p>
              </div>
              <Segmented<Sim>
                label={t('set.preferred')} value={s.preferredSim} onChange={(v) => { st.setPreferredSim(v).catch(() => {}); }}
                options={[{ value: 'MSFS2024', label: 'MSFS 2024' }, { value: 'MSFS2020', label: 'MSFS 2020' }]}
              />
            </div>
          )}
        </section>

        <AccountCard />
        <PtpCard />
        <ArchivesCard />
        <ShortcutsCard />

        <section className="set__card glass" aria-labelledby="set-lang">
          <div className="set__row">
            <div>
              <h2 id="set-lang" className="set__h">{t('set.language')}</h2>
              <p className="set__hint">{t('set.languageHint')}</p>
            </div>
            <Segmented<Lang>
              label={t('lang.label')} value={lang} onChange={setLang}
              options={[{ value: 'ru', label: 'Русский' }, { value: 'en', label: 'English' }]}
            />
          </div>
        </section>

        <section className="set__card glass" aria-labelledby="set-downloads">
          <div className="set__row">
            <div>
              <h2 id="set-downloads" className="set__h">{t('set.downloads')}</h2>
              <p className="set__hint">{t('set.downloadsHint')}</p>
              <p className="set__hint num">{s.downloadsDir}</p>
            </div>
            <Button variant="glass" icon={<FolderOpen size={16} />} onClick={() => send({ type: 'folder.open', payload: { path: s.downloadsDir } })}>
              {t('dl.openFolder')}
            </Button>
          </div>
        </section>

        <section className="set__card glass" aria-labelledby="set-cache">
          <div className="set__row">
            <div>
              <h2 id="set-cache" className="set__h">{t('set.cache')}</h2>
              <p className="set__hint num">{t('set.cacheHint', { size: fmtBytes(s.imageCacheBytes) })}</p>
            </div>
            <Button
              variant="glass" icon={clearing ? <Loader2 size={16} className="spin" /> : <Trash2 size={16} />}
              disabled={clearing || s.imageCacheBytes === 0} onClick={clearCache}
            >
              {t('set.cacheClear')}
            </Button>
          </div>
        </section>
      </div>
    </div>
  );
}

function PathField({ sim, value, required }: { sim: Sim; value: string | null; required?: boolean }) {
  const { t } = useI18n();
  const st = useSettings();
  const id = useId();
  const year = sim === 'MSFS2024' ? '2024' : '2020';
  const [draft, setDraft] = useState(value ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [saved, setSaved] = useState(false);
  const editing = useRef(false);

  // Значение изменилось снаружи (автопоиск, выбор папки) — подтягиваем в поле
  useEffect(() => { if (!editing.current) setDraft(value ?? ''); }, [value]);
  useEffect(() => {
    if (!saved) return;
    const timer = window.setTimeout(() => setSaved(false), 2200);
    return () => window.clearTimeout(timer);
  }, [saved]);

  const commit = async (raw: string) => {
    const next = raw.trim();
    if (next === (value ?? '')) { setError(''); return; }
    if (required && !next) { setError(t('set.pathRequired')); return; }
    setBusy(true); setError('');
    try {
      await st.setPath(sim, next || null);
      setSaved(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally { setBusy(false); }
  };

  const browse = async () => {
    setError('');
    try {
      const picked = await st.pickFolder(sim);
      if (picked) { setDraft(picked); await commit(picked); }
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const clear = () => { setDraft(''); void commit(''); };

  return (
    <div className="path">
      <div className="path__label">
        <label htmlFor={id}>{t('set.pathFor', { year })}</label>
        <span className={`tag ${required ? 'tag--req' : ''}`}>{required ? t('set.required') : t('set.optional')}</span>
      </div>
      <div className="path__row">
        <input
          id={id} className={`path__input num ${error ? 'is-bad' : ''}`} type="text" spellCheck={false} value={draft}
          placeholder={t('set.pathPlaceholder')} disabled={busy}
          aria-invalid={!!error} aria-describedby={error ? `${id}-err` : undefined}
          onFocus={() => { editing.current = true; }}
          onChange={(e) => { setDraft(e.target.value); setError(''); }}
          onBlur={() => { editing.current = false; void commit(draft); }}
          onKeyDown={(e) => { if (e.key === 'Enter') (e.target as HTMLInputElement).blur(); else if (e.key === 'Escape') { setDraft(value ?? ''); setError(''); } }}
        />
        <Button variant="glass" icon={busy ? <Loader2 size={16} className="spin" /> : <FolderOpen size={16} />} disabled={busy} onClick={browse}>
          {t('set.browse')}
        </Button>
        {/* Слот под «×» есть у обоих полей, чтобы «Обзор…» стояли в один столбец */}
        <span className="path__slot">
          {!required && value && (
            <button className="icon-btn" aria-label={t('set.pathClear', { year })} title={t('set.pathClear', { year })} disabled={busy} onClick={clear}>
              <X size={18} />
            </button>
          )}
        </span>
      </div>
      <p className="path__status" aria-live="polite">
        {error
          ? <span id={`${id}-err`} className="path__err" role="alert"><AlertCircle size={15} aria-hidden /> {error}</span>
          : saved
            ? <span className="path__ok"><Check size={15} aria-hidden /> {t('set.saved')}</span>
            : !value && <span className="muted">{required ? t('set.notSetRequired') : t('set.notSet')}</span>}
      </p>
    </div>
  );
}

function AccountCard() {
  const { t } = useI18n();
  const [status, setStatus] = useState<AccountStatus | null>(null);
  const [error, setError] = useState('');
  const [waiting, setWaiting] = useState(false);
  const alive = useRef(true);
  useEffect(() => () => { alive.current = false; }, []);

  const check = () => {
    setError('');
    request('account.status', undefined)
      .then((r) => { if (alive.current) setStatus(r); })
      .catch((e) => { if (alive.current) setError(e instanceof Error ? e.message : String(e)); });
  };
  useEffect(check, []);

  const login = () => {
    setWaiting(true); setError('');
    // Пока окно входа открыто, ответа нет: ограничение по времени снимаем
    request('account.login', undefined, { timeoutMs: 0 })
      .then((r) => { if (alive.current) setStatus(r); })
      .catch((e) => { if (alive.current) setError(e instanceof Error ? e.message : String(e)); })
      .finally(() => { if (alive.current) setWaiting(false); });
  };

  const line = waiting ? t('set.accountOpened')
    : error ? t('set.accountError', { error })
    : !status ? t('set.accountChecking')
    : status.loggedIn ? (status.name ? t('set.accountIn', { name: status.name }) : t('set.accountInAnon'))
    : t('set.accountOut');

  return (
    <section className="set__card glass" aria-labelledby="set-account">
      <div className="set__row">
        <div>
          <h2 id="set-account" className="set__h">{t('set.account')}</h2>
          <p className="set__hint">{t('set.accountHint')}</p>
          <p className={`set__hint ${status?.loggedIn ? 'set__ok' : ''}`} role="status" aria-live="polite">{line}</p>
        </div>
        <Button
          variant={status?.loggedIn ? 'glass' : 'primary'}
          icon={waiting ? <Loader2 size={16} className="spin" /> : <LogIn size={16} />}
          disabled={waiting} onClick={login}
        >
          {status?.loggedIn ? t('set.accountRelogin') : t('set.accountLogin')}
        </Button>
      </div>
    </section>
  );
}

function PtpCard() {
  const { t } = useI18n();
  const [status, setStatus] = useState<PtpStatus | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const alive = useRef(true);
  useEffect(() => () => { alive.current = false; }, []);

  const run = (type: 'ptp.install' | 'ptp.remove') => {
    setBusy(true); setError('');
    // Скачивание может идти долго: ограничение по времени снимаем
    request(type, undefined, { timeoutMs: 0 })
      .then((r) => { if (alive.current) setStatus(r); })
      .catch((e) => { if (alive.current) setError(e instanceof Error ? e.message : String(e)); })
      .finally(() => { if (alive.current) setBusy(false); });
  };
  useEffect(() => {
    request('ptp.status', undefined)
      .then((r) => { if (alive.current) setStatus(r); })
      .catch((e) => { if (alive.current) setError(e instanceof Error ? e.message : String(e)); });
  }, []);

  const source = status?.source ?? 'github.com/StarNumber12046/PMDG-Livery-Extractor';
  const line = busy ? t('set.ptpBusy')
    : error ? t('set.ptpError', { error })
    : !status ? t('set.ptpChecking')
    : status.installed ? (status.version ? t('set.ptpOn', { version: status.version }) : t('set.ptpOnNoVer'))
    : t('set.ptpOff');

  return (
    <section className="set__card glass" aria-labelledby="set-ptp">
      <div className="set__row">
        <div>
          <h2 id="set-ptp" className="set__h">{t('set.ptp')}</h2>
          <p className="set__hint">{t('set.ptpHint', { source })}</p>
          <p className={`set__hint ${status?.installed && !error ? 'set__ok' : ''}`} role="status" aria-live="polite">{line}</p>
          <p className="set__hint">
            <a href={`https://${source}`} target="_blank" rel="noreferrer" onClick={(e) => { e.preventDefault(); send({ type: 'link.open', payload: { url: `https://${source}` } }); }}>
              <ExternalLink size={12} /> {t('set.ptpRepo')}
            </a>
          </p>
        </div>
        {status?.installed
          ? <Button variant="glass" icon={busy ? <Loader2 size={16} className="spin" /> : <Trash2 size={16} />} disabled={busy} onClick={() => run('ptp.remove')}>{t('set.ptpRemove')}</Button>
          : <Button variant="primary" icon={busy ? <Loader2 size={16} className="spin" /> : <Download size={16} />} disabled={busy || !status} onClick={() => run('ptp.install')}>{t('set.ptpInstall')}</Button>}
      </div>
    </section>
  );
}

// Чем приложение распаковывает RAR и 7z: своих распаковщиков нет, берётся 7-Zip или tar.exe из Windows
function ArchivesCard() {
  const { t } = useI18n();
  const [st, setSt] = useState<ArchivesStatus | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    let alive = true;
    request('archives.status', undefined)
      .then((r) => { if (alive) setSt(r); })
      .catch((e) => { if (alive) setError(e instanceof Error ? e.message : String(e)); });
    return () => { alive = false; };
  }, []);
  const line = error ? t('set.arcError', { error }) : !st ? t('set.arcChecking') : st.available ? t('set.arcOn', { tool: st.tool }) : t('set.arcOff');
  return (
    <section className="set__card glass" aria-labelledby="set-arc">
      <div className="set__row">
        <div>
          <h2 id="set-arc" className="set__h">{t('set.arc')}</h2>
          <p className="set__hint">{t('set.arcHint')}</p>
          <p className={`set__hint ${st?.available && !error ? 'set__ok' : ''}`} role="status" aria-live="polite" data-testid="arc-status">{line}</p>
          {st && !st.available && (
            <p className="set__hint">
              <a href="https://www.7-zip.org/" target="_blank" rel="noreferrer" onClick={(e) => { e.preventDefault(); send({ type: 'link.open', payload: { url: 'https://www.7-zip.org/' } }); }}>
                <ExternalLink size={12} /> {t('set.arcGet')}
              </a>
            </p>
          )}
        </div>
      </div>
    </section>
  );
}

function ShortcutsCard() {
  const { t } = useI18n();
  const toast = useToast();
  const [st, setSt] = useState<ShortcutStatus | null>(null);
  const [busy, setBusy] = useState<'desktop' | 'startMenu' | null>(null);
  useEffect(() => {
    let alive = true;
    request('shortcut.status', undefined).then((r) => { if (alive) setSt(r); }).catch(() => {});
    return () => { alive = false; };
  }, []);
  const make = (place: 'desktop' | 'startMenu') => {
    setBusy(place);
    request('shortcut.create', { place })
      .then((r) => { setSt(r); toast({ kind: 'success', title: t(place === 'desktop' ? 'set.scDesktopDone' : 'set.scStartDone') }); })
      .catch((e) => toast({ kind: 'error', title: t('set.scFailed'), text: e instanceof Error ? e.message : String(e) }))
      .finally(() => setBusy(null));
  };
  const row = (place: 'desktop' | 'startMenu', done: boolean | undefined, label: string) => (
    <Button
      variant="glass" disabled={busy !== null || !st} onClick={() => make(place)}
      icon={busy === place ? <Loader2 size={16} className="spin" /> : done ? <Check size={16} /> : <MonitorSmartphone size={16} />}
    >
      {done ? t('set.scAgain', { place: label }) : label}
    </Button>
  );
  return (
    <section className="set__card glass" aria-labelledby="set-sc">
      <div className="set__row">
        <div>
          <h2 id="set-sc" className="set__h">{t('set.sc')}</h2>
          <p className="set__hint">{t('set.scHint')}</p>
        </div>
        <div className="set__actions">
          {row('desktop', st?.desktop, t('set.scDesktop'))}
          {row('startMenu', st?.startMenu, t('set.scStart'))}
        </div>
      </div>
    </section>
  );
}
