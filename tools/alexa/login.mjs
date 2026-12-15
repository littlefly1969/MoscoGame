import { channel } from 'node:diagnostics_channel';
import { Notice } from './echo.mjs';

const requests = channel('http.server.request.start');

export function login(remote, path, signal, port=0) {
  return new Promise((resolve, reject) => {
    let listening = 0, finished = false, missingReturn = false;
    // alexa-cookie2 forwards browser compression preferences to its legacy
    // response rewriter. Only change requests to this temporary loopback proxy.
    function prepare({ request, response }) {
      if (!listening || request.socket.localAddress !== '127.0.0.1' ||
          request.socket.localPort !== listening) return;
      request.headers['accept-encoding'] = 'identity';
      delete request.headers['if-none-match'];
      delete request.headers['if-modified-since'];
      // http-proxy copies the upstream length, even when rewriting links has
      // changed the body size. Let Node frame this response after rewriting.
      const writeHead = response.writeHead;
      response.writeHead = function(status, ...args) {
        if (request.method !== 'HEAD' && status >= 200 && status !== 204 && status !== 304 &&
            !this.hasHeader('location') && this.hasHeader('content-length')) {
          this.removeHeader('content-length');
        }
        return writeHead.call(this, status, ...args);
      };
      // Never print or store the callback, query, cookies or provider errors.
      if (/^\/(?:www\.amazon\.(?:it|com)\/)?ap\/maplanding(?:[?#]|$)/.test(request.url)) {
        response.once('finish', () => {
          if (!finished && response.statusCode === 404 && !missingReturn) {
            missingReturn = true;
            console.error('Amazon ha risposto 404 al ritorno dalla verifica. Attendi la conferma nel terminale.');
          }
        });
      }
    }
    function finish(message) {
      if (finished) return;
      finished = true;
      if (listening) requests.unsubscribe(prepare);
      clearTimeout(timer);
      signal.removeEventListener('abort', cancel);
      if (message) reject(new Notice(message));
      else resolve();
    }
    const cancel = () => finish('Accesso Amazon interrotto.');
    const failed = () => finish(missingReturn ?
      'Accesso Amazon non confermato dopo il 404. Riprova in una nuova finestra privata sul PC.' :
      'Sessione Amazon non confermata. Chiudi la pagina e riprova.');
    const timer = setTimeout(() => missingReturn ? failed() :
      finish('Tempo di accesso Amazon scaduto dopo 5 minuti. Ripeti l’associazione.'), 300000);
    timer.unref();
    if (signal.aborted) return cancel();
    signal.addEventListener('abort', cancel, { once: true });
    const options = {
      amazonPage: 'amazon.it', baseAmazonPage: 'amazon.it', amazonPageProxyLanguage: 'it_IT',
      acceptLanguage: 'it-IT', setupProxy: true, proxyOnly: true, proxyListenBind: '127.0.0.1',
      proxyOwnIp: '127.0.0.1', proxyPort: port, proxyLogLevel: 'silent', formerDataStorePath: path,
      cookieRefreshInterval: 0, usePushConnection: false, useWsMqtt: false, logger: () => {},
    };
    function ready(error) {
      if (finished) return;
      if (!error) return finish();
      // The dependency first calls back with a local address, then with the login result.
      const invite = /Please open http:\/\/127\.0\.0\.1:(\d+)\//.exec(error.message);
      if (!invite) return failed();
      const actual = Number(invite[1]);
      if (listening || !actual || actual > 65535 || (port && actual !== port) ||
          (options.proxyPort && options.proxyPort !== actual)) return failed();
      listening = actual;
      requests.subscribe(prepare);
      console.log((port ? 'Apri nel browser del PC collegato via SSH ' : 'Apri sullo stesso computer ') +
        'http://127.0.0.1:' + listening + '/');
    }
    try { remote.init(options, ready, null); }
    catch { failed(); }
  });
}
