import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      "/api/notifications": {
        target: "http://localhost:8081",
        changeOrigin: true,
      },
      "/api/reconciliation": {
        target: "http://localhost:8082",
        changeOrigin: true,
      },
      "/notifications-health": {
        target: "http://localhost:8081",
        changeOrigin: true,
        rewrite: () => "/health",
      },
      "/reconciliation-health": {
        target: "http://localhost:8082",
        changeOrigin: true,
        rewrite: () => "/health",
      },
      "/api": {
        target: "http://localhost:8080",
        changeOrigin: true,
      },
      "/health": {
        target: "http://localhost:8080",
        changeOrigin: true,
      },
    },
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./src/test-setup.ts"],
  },
});
