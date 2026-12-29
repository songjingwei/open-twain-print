import { defineConfig } from "vite";
import solid from "vite-plugin-solid";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = fileURLToPath(new URL(".", import.meta.url));
const outDir = path.resolve(root, "../../src/OpenTwainPrint.Agent/wwwroot");

export default defineConfig({
  plugins: [solid()],
  build: {
    outDir,
    emptyOutDir: true,
    sourcemap: false,
  },
});
