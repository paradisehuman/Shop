import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 3000,
    // The same path that nginx.conf uses, so the browser only ever talks to one origin and needs no CORS.
    proxy: {
      '/backend': {
        target: process.env.SHOP_API ?? 'http://localhost:8080',
        rewrite: (path) => path.replace(/^\/backend/, ''),
      },
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: './src/test-setup.ts',
  },
})
