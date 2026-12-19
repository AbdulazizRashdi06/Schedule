import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// In development the API runs on :5085 (dotnet run); in production the API serves the built files itself.
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    // Keep the browser's Host so cookie-authenticated requests match the API's origin check.
    proxy: { '/api': { target: 'http://localhost:5085', changeOrigin: false } },
  },
})
