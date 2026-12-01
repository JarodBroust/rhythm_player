// Petit serveur local du simulateur : node server.js  puis  http://localhost:<SIM_PORT>/ (8642 par défaut)
// Sert la page du simulateur, les images du jeu (SIM_ASSETS_DIR) et enregistre les résultats.
const http = require('http');
const fs = require('fs');
const path = require('path');

// Réglages lus dans ../.env (voir .env.example) ; les variables d'environnement déjà définies sont prioritaires.
const PROJECT = path.join(__dirname, '..');
try {
  for (const line of fs.readFileSync(path.join(PROJECT, '.env'), 'utf8').split(/\r?\n/)) {
    const m = line.match(/^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$/);
    if (m && !(m[1] in process.env)) process.env[m[1]] = m[2].replace(/^(['"])(.*)\1$/, '$2');
  }
} catch {}

const PORT = +(process.env.SIM_PORT || 8642);
const ROOT = __dirname;
const ASSETS = path.resolve(PROJECT, process.env.SIM_ASSETS_DIR || 'source/examplePage_files');
const OUT = path.join(__dirname, 'resultats');
fs.mkdirSync(OUT, { recursive: true });
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.webp': 'image/webp', '.svg': 'image/svg+xml', '.json': 'application/json' };

http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (req.method === 'POST' && ['/geometry', '/result'].includes(url.pathname)) {
    let body = '';
    req.on('data', c => { body += c; });
    req.on('end', () => {
      fs.writeFileSync(path.join(OUT, url.pathname.slice(1) + '.json'), body);
      res.writeHead(204).end();
    });
    return;
  }
  let file;
  if (url.pathname === '/') file = path.join(ROOT, 'index.html');
  else if (url.pathname.startsWith('/assets/')) file = path.join(ASSETS, path.basename(url.pathname));
  else file = path.join(ROOT, path.basename(url.pathname));
  fs.readFile(file, (err, data) => {
    if (err) { res.writeHead(404).end('introuvable'); return; }
    res.writeHead(200, { 'Content-Type': TYPES[path.extname(file)] || 'application/octet-stream', 'Cache-Control': 'no-store' }).end(data);
  });
}).listen(PORT, '127.0.0.1', () => console.log('Simulateur : http://localhost:' + PORT + '/'));
