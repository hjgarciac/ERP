import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './app/App';
import { initI18n } from './shared/i18n';
import { initTheme } from './shared/theme/theme';
import './index.css';

initTheme();

void initI18n().then(() => {
  const root = document.getElementById('root');
  if (!root) throw new Error('Falta #root en index.html');
  createRoot(root).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
});
