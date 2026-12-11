import { fileURLToPath, URL } from 'node:url';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig, loadEnv } from 'vite';

// El puerto 5173 está registrado como origen del cliente erp-web en Keycloak (deploy/local/.env: KEYCLOAK_WEB_ORIGIN).
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  const apiTarget = env['VITE_API_PROXY_TARGET'] ?? 'http://localhost:5080';
  return {
    plugins: [react(), tailwindcss()],
    resolve: {
      alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
    },
    server: {
      port: 5173,
      strictPort: true,
      // Mismo origen para la SPA y la Api en desarrollo: sin CORS. En producción, un proxy inverso hace lo mismo.
      proxy: {
        '/api': { target: apiTarget, changeOrigin: false },
      },
    },
    preview: { port: 5173, strictPort: true },
  };
});
