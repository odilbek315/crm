import {StrictMode} from 'react';
import {createRoot} from 'react-dom/client';
import App from './App.tsx';
import './index.css';
import './themes.css';
import { applyPrefs, loadPrefs } from './lib/theme';

applyPrefs(loadPrefs()); // birinchi chizishdan oldin: miltillamasin

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
