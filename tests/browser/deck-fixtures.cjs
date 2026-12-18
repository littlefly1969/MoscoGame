// Only the freshly registered browser account owns these cards.
// Use the browser's own transport so proxy/host rules also apply in the release test.
const assert = require('node:assert/strict');

async function importDeck(page, name, cards) {
  const statuses = await page.evaluate(async ({name,cards}) => {
    const results = [];
    for (const card of cards) {
      const response = await fetch('/api/cards?deck='+encodeURIComponent(name), {
        method:'POST', headers:{'X-Mosco':'1','Content-Type':'application/json'},
        body:JSON.stringify(card)
      });
      results.push(response.status);
    }
    return results;
  }, {name,cards});
  assert.ok(statuses.every(n => n >= 200 && n < 300), 'Card imports failed in '+name+' · HTTP '+statuses.join(', '));
}

// Exercise the real protocol using an isolated local responder.
async function localConnector(page) {
  const model = 'simulato';
  const endpoint = new URL('/api/chat/',page.url()).href;
  const headers = {'X-Mosco':'1'};
  async function send(path, data) {
    const response = await page.request.post(endpoint+path,{headers,data});
    assert.ok(response.ok(), path+' '+response.status());
    return response.json();
  }
  const {token} = await send('link',{});
  headers.Authorization = 'Bearer '+token;
  const poll = ()=>send('poll',{protocol:2,model});
  await poll();
  return {
    poll,
    async nextJob() {
      for (let i=0; i<120; i++) {
        const {job} = await poll();
        if (job) return job;
        await page.waitForTimeout(100);
      }
      assert.fail('Nessuna richiesta di generazione ricevuta dal connettore.');
    },
    reply: (job,card)=>send('result',{id:job.id,reviewed:!!card,model,card})
  };
}

const quiz = [
  {game:'quiz',prompt:'Quanti lati ha un esagono?',answer:'Sei',explanation:'Un esagono è un poligono di sei lati.'},
  {game:'quiz',prompt:'Quale pianeta è detto pianeta rosso?',answer:'Marte',explanation:'Il colore è dovuto agli ossidi di ferro.'},
];
const words = [
  ['Finestra','vetro','tenda','aprire','casa','cornice'],
  ['Treno','binario','stazione','viaggio','ruote','vagone'],
  ['Guanto','dito','mano','freddo','inverno','lana'],
  ['Penna','carta','inchiostro','scrivere','tappo','matita'],
  ['Orchidea','fiore','pianta','vaso','radice','petalo'],
  ['Moneta','metallo','euro','spesa','resto','portafoglio'],
].map(([answer,...forbidden]) => ({game:'words',prompt:answer,answer,forbidden}));

module.exports = {importDeck,localConnector,quiz,words};
