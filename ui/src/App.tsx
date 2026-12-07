import { useState } from 'react';
import type { AddonCard } from './bridge/types';
import { useI18n } from './i18n';
import { Sidebar, TitleBar, type Screen } from './components/Shell';
import { ConfirmDialog } from './components/ConfirmDialog';
import { FilePicker } from './components/FilePicker';
import { useDownloads } from './state/downloads';
import { useSettings } from './state/settings';
import { Catalog } from './screens/Catalog';
import { Downloads } from './screens/Downloads';
import { Favorites } from './screens/Favorites';
import { Installed } from './screens/Installed';
import { Settings } from './screens/Settings';
import { Trending } from './screens/Trending';
import { DetailsPanel } from './screens/DetailsPanel';

export function App() {
  const { t } = useI18n();
  const settings = useSettings();
  const downloads = useDownloads();
  const [screen, setScreen] = useState<Screen>('catalog');
  const [selected, setSelected] = useState<AddonCard | null>(null);

  const navigate = (s: Screen) => { setSelected(null); setScreen(s); };

  return (
    <div className="app">
      <TitleBar />
      <div className="app__main">
        <Sidebar screen={screen} onNavigate={navigate} />
        <main className="app__screen">
          {/* Каталог не размонтируется: при возврате сохраняются фильтры и прокрутка.
              Пока открыта панель, он inert — фокус и клики не уходят под неё. */}
          <div
            className="screen"
            hidden={screen !== 'catalog'}
            {...({ inert: selected ? '' : undefined } as object)}
          >
            <Catalog onOpen={setSelected} />
          </div>
          {screen !== 'catalog' && (
            <div className="screen" {...({ inert: selected ? '' : undefined } as object)}>
              {screen === 'trending' && <Trending onOpen={setSelected} />}
              {screen === 'favorites' && <Favorites onOpen={setSelected} onGoCatalog={() => navigate('catalog')} />}
              {screen === 'downloads' && <Downloads onOpen={setSelected} onGoCatalog={() => navigate('catalog')} />}
              {screen === 'installed' && <Installed onOpen={setSelected} onGoCatalog={() => navigate('catalog')} />}
              {screen === 'settings' && <Settings />}
            </div>
          )}
          {selected && (
            <DetailsPanel key={selected.id} card={selected} onClose={() => setSelected(null)} onOpenOther={setSelected} />
          )}
        </main>
      </div>

      {downloads.picker && (
        <FilePicker request={downloads.picker} onConfirm={downloads.confirmPicker} onCancel={downloads.closePicker} />
      )}

      {settings.prompt && (
        <ConfirmDialog
          tone="primary"
          title={t('path.missingTitle')}
          text={t(settings.prompt === 'MSFS2024' ? 'path.missingText2024' : 'path.missingText2020')}
          confirmLabel={t('path.open')}
          cancelLabel={t('path.later')}
          onConfirm={() => { settings.closePrompt(); navigate('settings'); }}
          onCancel={settings.closePrompt}
        />
      )}
    </div>
  );
}
