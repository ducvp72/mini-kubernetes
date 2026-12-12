'use strict';

const { createApp } = require('./app');
const { normalizeBasePath } = require('./ssr');

const port = Number(process.env.PORT) || 3001;
const openApiUrl = process.env.OPEN_API_URL || 'http://open-api:8080';
const basePath = normalizeBasePath(process.env.BASE_PATH ?? '/admin');

let draining = false;

const app = createApp({
  openApiUrl,
  basePath,
  isDraining: () => draining
});

const server = app.listen(port, () => {
  console.log(
    JSON.stringify({
      timestamp: new Date().toISOString(),
      level: 'info',
      message: `order-admin listening on port ${port}`,
      basePath,
      openApiUrl
    })
  );
});

function shutdown(signal) {
  if (draining) {
    return;
  }
  draining = true;
  console.log(
    JSON.stringify({
      timestamp: new Date().toISOString(),
      level: 'info',
      message: `Received ${signal}; draining order-admin server`
    })
  );

  server.close(() => {
    process.exit(0);
  });

  setTimeout(() => {
    process.exit(1);
  }, 10000).unref();
}

process.on('SIGTERM', () => shutdown('SIGTERM'));
process.on('SIGINT', () => shutdown('SIGINT'));
