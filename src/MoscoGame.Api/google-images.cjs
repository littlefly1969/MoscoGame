// One temporary, logged-out page. Only Google-hosted previews are decoded.
// Links to publishers are shown for attribution and never fetched by the server.
'use strict';
const {chromium} = require('playwright');

function permitted(request) {
  const url = new URL(request.url());
  if (url.protocol !== 'https:' || url.port || url.username || url.password) return false;
  const host = url.hostname;
  if (request.method() !== 'GET') return false;
  if (request.isNavigationRequest())
    return host === 'www.google.com' && url.pathname === '/search';
  if (!['image','script','stylesheet','font','xhr','fetch'].includes(request.resourceType())) return false;
  return host === 'www.google.com' || host === 'www.gstatic.com' ||
    host === 'encrypted-tbn.gstatic.com' || /^encrypted-tbn[0-9]\.gstatic\.com$/.test(host);
}

function collect() {
  const results = [];
  const seen = new Set();
  for (const image of document.images) {
    if (results.length >= 50) break;
    if (image.naturalWidth < 160 || image.naturalHeight < 160 || !image.getClientRects().length) continue;
    const src = image.currentSrc || image.src;
    if (!/^data:image\/(jpeg|png|webp);base64,/i.test(src) &&
        !/^https:\/\/encrypted-tbn[0-9]?\.gstatic\.com\//.test(src)) continue;
    if (src.length>260000 || seen.has(src)) continue;
    const cell = image.closest('[data-lpage],[data-docid],[data-ri],[data-attrid="images universal"],[data-ved][jsname][role="button"]');
    const anchor = image.closest('a[href]') || cell?.querySelector('a[href*="imgrefurl="],a[href^="https://"]');
    let source = cell?.getAttribute('data-lpage') || anchor?.href;
    if (!source) continue;
    try {
      let url = new URL(source,location.href);
      if (url.hostname === 'www.google.com')
        url = new URL(url.searchParams.get('imgrefurl') || url.searchParams.get('url') || '');
      if (url.protocol !== 'https:' || url.username || url.password || url.port ||
          /(^|\.)(google\.com|gstatic\.com)$/.test(url.hostname) || url.href.length>300) continue;
      seen.add(src);
      results.push({source:url.href,src});
    } catch { continue; }
  }
  return results;
}

async function lookup(browser, name, pageNumber) {
  const context = await browser.newContext({locale:'it-IT',serviceWorkers:'block',acceptDownloads:false});
  try {
    let blocked;
    const previews=new Map();
    await context.route('**/*',async route=>{
      const req=route.request();
      if(!permitted(req)) return route.abort();
      try {
        const response=await route.fetch({maxRedirects:0,timeout:6500});
        if(response.status()>=300 && response.status()<400){
          if(req.isNavigationRequest()){
            const dest=new URL(response.headers().location,req.url());
            blocked=dest.hostname==='consent.google.com'?'consent':
              dest.pathname.startsWith('/sorry')?'challenge':'denied';
          }
          return route.abort();
        }
        if(req.resourceType()==='image' && response.ok() && previews.size<100 &&
            /^https:\/\/encrypted-tbn[0-9]?\.gstatic\.com\//.test(req.url())){
          const bytes=await response.body();
          if(bytes.length<=195000) previews.set(req.url(),bytes.toString('base64'));
        }
        await route.fulfill({response});
      } catch {await route.abort().catch(()=>{});}
    });
    const page=await context.newPage();
    const q=new URLSearchParams({q:name,udm:'2',hl:'it',safe:'active',start:String(pageNumber*50)});
    let response;
    try {
      response=await page.goto('https://www.google.com/search?'+q,{timeout:8500,waitUntil:'domcontentloaded'});
    } catch(error) {
      return {error:blocked || (error.name==='TimeoutError'?'timeout':'network')};
    }
    if(response?.status()===429) return {error:'limit'};
    if(!response?.ok()) return {error:'denied'};
    if (await page.locator('#captcha-form,iframe[src*="recaptcha"],form[action*="/sorry/"]').count())
      return {error:'challenge'};
    if (await page.locator('form[action*="consent.google"]').count()) return {error:'consent'};
    for(let i=0;i<5;i++){
      await page.waitForTimeout(380);
      await page.evaluate(()=>window.scrollBy(0,innerHeight));
    }
    const candidates=await page.evaluate(collect);
    const rows=[];
    for(const {source,src} of candidates) {
      if(src.startsWith('data:')) {
        rows.push({source,image:src.slice(src.indexOf(',')+1)});
      } else {
        const image=previews.get(src);
        if(image && image.length<=260000) rows.push({source,image});
      }
    }
    return {rows,error:rows.length?null:'empty'};
  } finally {await context.close();}
}

async function main(){
  const {name,page}=JSON.parse(require('node:fs').readFileSync(0,'utf8'));
  if(typeof name!=='string'||!name.length||name.length>200||!Number.isInteger(page)||page<0||page>100) throw Error();
  const browser=await chromium.launch({headless:true,timeout:6000});
  try { process.stdout.write(JSON.stringify(await lookup(browser,name,page))); }
  finally {await browser.close();}
}
if(require.main===module) main().catch(()=>{process.exitCode=1;});
module.exports={lookup,permitted,collect};
