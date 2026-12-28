// Loaded in <head> so the theme applies before the first paint.
(() => {
  const root = document.documentElement;
  const read = () => { try { return localStorage.getItem('zerosrv-theme'); } catch { return null; } };
  const system = () => (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
  root.dataset.theme = read() ?? system();

  window.zerosrv = {
    toggleTheme() {
      root.dataset.theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
      try { localStorage.setItem('zerosrv-theme', root.dataset.theme); } catch { /* private mode */ }
    },
    async copy(text) {
      try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
    },
  };
})();
