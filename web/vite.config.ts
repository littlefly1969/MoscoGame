import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  const target = env.MOSCO_API_TARGET ?? 'https://localhost:8443';

  return {
    plugins: [react()],
    server: {
      proxy: {
        '/api': { target, changeOrigin: true },
        '/hub': { target, changeOrigin: true, ws: true }
      }
    },
    build: { target: 'chrome90' }
  };
});
