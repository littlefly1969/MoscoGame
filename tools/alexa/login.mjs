import { Notice } from './echo.mjs';

export function login(remote, path, signal, port=0) {
  return new Promise((resolve, reject) => {
    const fail = () => reject(new Notice('Accesso non concluso. Chiudi la pagina e riprova.'));
    signal.addEventListener('abort', fail, { once: true });
    const timer = setTimeout(fail, 300000);
    timer.unref();
    const options = {
      amazonPage: 'amazon.it', baseAmazonPage: 'amazon.it', amazonPageProxyLanguage: 'it_IT',
      acceptLanguage: 'it-IT', setupProxy: true, proxyOnly: true, proxyListenBind: '127.0.0.1',
      proxyOwnIp: '127.0.0.1', proxyPort: port, proxyLogLevel: 'silent', formerDataStorePath: path,
      cookieRefreshInterval: 0, usePushConnection: false, useWsMqtt: false, logger: () => {},
    };
    remote.init(options, error => {
      // The dependency first calls back with a local address, then with the login result.
      if (error && /Please open http:\/\/127\.0\.0\.1:\d+\//.test(error.message) &&
          Number.isInteger(options.proxyPort) && options.proxyPort > 0) {
        if (port && options.proxyPort!==port) return fail();
        console.log((port ? 'Apri nel browser del PC collegato via SSH ' : 'Apri sullo stesso computer ') +
          'http://127.0.0.1:' + options.proxyPort + '/');
        return;
      }
      clearTimeout(timer);
      signal.removeEventListener('abort', fail);
      if (error) fail();
      else resolve();
    }, null);
  });
}
