import fs from "node:fs";
import path from "node:path";

const root = path.resolve(import.meta.dirname);
const srcDir = path.join(root, "src");
const iconDir = path.join(root, "icons");

function symbolFor(file) {
  const raw = fs.readFileSync(path.join(iconDir, file), "utf8");
  const m = raw.match(/<svg[^>]*>([\s\S]*)<\/svg>/);
  if (!m) throw new Error("bad icon: " + file);
  const inner = m[1].replace(/\s+/g, " ").trim();
  const name = path.basename(file, ".svg");
  return `<symbol id="i-${name}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round">${inner}</symbol>`;
}

const icons = fs.readdirSync(iconDir).filter((f) => f.endsWith(".svg")).sort();
const sprite = `<svg class="sprite" aria-hidden="true">${icons.map(symbolFor).join("")}</svg>`;

fs.copyFileSync(path.join(srcDir, "styles.css"), path.join(root, "styles.css"));

const pages = fs
  .readdirSync(srcDir)
  .filter((f) => f.endsWith(".html"))
  .sort();

for (const file of pages) {
  let html = fs.readFileSync(path.join(srcDir, file), "utf8");
  html = html.replace("<!--SPRITE-->", sprite);
  fs.writeFileSync(path.join(root, file), html);
}

// dark comparison: same editor, dark tokens
const editor = fs.readFileSync(path.join(root, "03-editor.html"), "utf8");
const dark = editor
  .replace("<title>CustomTrigger — 積木編輯器</title>", "<title>CustomTrigger — 積木編輯器（深色）</title>")
  .replace('<body class="win">', '<body class="win dark">');
fs.writeFileSync(path.join(root, "06-editor-dark.html"), dark);

const links = [
  ["01-main-list.html", "① 主視窗 · 捷徑清單"],
  ["02-main-empty.html", "① 主視窗 · 空狀態"],
  ["03-editor.html", "② 積木編輯器（收合＋容器＋展開）"],
  ["04-add-panel.html", "③ ＋ 插入面板"],
  ["05-history.html", "④ 執行歷史（含展開結果）"],
  ["06-editor-dark.html", "深色對照（編輯器）"],
];
const index = `<!doctype html><html lang="zh-Hant"><head><meta charset="utf-8"><title>CustomTrigger 視覺樣張</title>
<link rel="stylesheet" href="styles.css"><style>body{overflow:auto}.wrap{max-width:760px;margin:0 auto;padding:48px 32px}.wrap h1{font-size:26px;margin:0 0 6px}.wrap p{color:#596174;margin:0 0 28px}.wrap a{display:block;padding:14px 16px;border:1px solid #e6e9ef;border-radius:10px;margin-bottom:10px;color:#1a1f2b;text-decoration:none;background:#fff}.wrap a:hover{border-color:#c9d0dc}</style></head>
<body><div class="wrap"><h1>CustomTrigger 視覺樣張</h1><p>1180×760 · 淺色為主 · 圖示 Lucide v0.468.0（ISC）</p>${links
  .map(([h, t]) => `<a href="${h}">${t}</a>`)
  .join("")}</div></body></html>`;
fs.writeFileSync(path.join(root, "index.html"), index);

console.log("built", pages.length, "pages + dark + index");
