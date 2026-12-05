import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';

// Шрифты лежат в сборке — без Google Fonts и интернета
import '@fontsource/onest/400.css';
import '@fontsource/onest/500.css';
import '@fontsource/onest/600.css';
import '@fontsource/unbounded/500.css';
import '@fontsource/unbounded/600.css';

import './styles/tokens.css';
import './styles/base.css';
import './styles/components.css';
import './styles/shell.css';
import './styles/catalog.css';
import './styles/details.css';
import './styles/lists.css';

import { I18nProvider } from './i18n';
import { FavoritesProvider } from './state/favorites';
import { ToastProvider } from './state/toast';
import { SettingsProvider } from './state/settings';
import { DownloadsProvider } from './state/downloads';
import { BackdropProvider } from './components/Backdrop';
import { App } from './App';

// Отключаем контекстное меню браузера — это приложение, не страница
window.addEventListener('contextmenu', (e) => {
  const el = e.target as HTMLElement;
  if (!el.closest('input, textarea')) e.preventDefault();
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <I18nProvider>
      <FavoritesProvider>
        <ToastProvider>
          <SettingsProvider>
            <DownloadsProvider>
              <BackdropProvider>
                <App />
              </BackdropProvider>
            </DownloadsProvider>
          </SettingsProvider>
        </ToastProvider>
      </FavoritesProvider>
    </I18nProvider>
  </StrictMode>,
);
