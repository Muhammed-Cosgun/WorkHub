import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import basicSsl from '@vitejs/plugin-basic-ssl';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  return {
    plugins: [react(), basicSsl()],
    server: {
      host: 'localhost',
      port: 5173,
      strictPort: true,
      proxy: {
        '/api': {
          target: env.VITE_API_PROXY_TARGET || 'http://localhost:5133',
          changeOrigin: false,
          // Secure cookies and antiforgery validation require the API to see the browser's HTTPS scheme.
          headers: { 'X-Forwarded-Proto': 'https' },
        },
      },
    },
  };
});
