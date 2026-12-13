const http = require('http');
const fs = require('fs');
const port = process.argv[2] || 8761;
const seconds = Number(process.argv[3] || 6);
const out = process.argv[4] || '_events.txt';

const req = http.get({ host: '127.0.0.1', port: port, path: '/events', headers: { Accept: 'text/event-stream' } }, (res) => {
  fs.writeFileSync(out, 'status ' + res.statusCode + '\n');
  res.setEncoding('utf8');
  res.on('data', (chunk) => fs.appendFileSync(out, chunk));
});
req.on('error', (e) => fs.appendFileSync(out, 'error ' + e.message + '\n'));
setTimeout(() => { req.destroy(); process.exit(0); }, seconds * 1000);
