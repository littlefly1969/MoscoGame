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
  let visible=0, sized=0, supported=0;
  // A thumbnail can sit inside a Google button while the publisher link is
  // in a sibling caption. Never leave the current result to find a source.
  function publisher(image) {
    const cell=image.closest('[data-lpage],[data-docid],[data-ri],[data-attrid="images universal"],[jsname="dTDiAc"]') ||
      image.closest('[data-ved][jsname][role="button"]');
    const links=[image.closest('[data-lpage]')?.getAttribute('data-lpage'),image.closest('a[href]')?.href];
    if (cell && !cell.querySelector('[data-docid]')) {
      for (const link of cell.querySelectorAll('a[href]')) links.push(link.href);
    }
    for (const link of links) {
      if (!link) continue;
      try {
        let url=new URL(link,location.href);
        if (url.hostname==='www.google.com') {
          const target=url.searchParams.get('imgrefurl') || url.searchParams.get('url') ||
            (url.pathname==='/url' && url.searchParams.get('q'));
          if (!target) continue;
          url=new URL(target);
        }
        if (url.protocol==='https:' && !url.username && !url.password && !url.port &&
            !/(^|\.)(google\.com|gstatic\.com)$/.test(url.hostname) && url.href.length<=300) return url.href;
      } catch { continue; }
    }
  }
  for (const image of document.images) {
    if (results.length >= 50) break;
    if (!image.naturalWidth || !image.getClientRects().length) continue;
    visible++;
    if (Math.min(image.naturalWidth,image.naturalHeight)<112) continue;
    sized++;
    const src = image.currentSrc || image.src;
    if (!/^data:image\/(jpeg|png|webp);base64,/i.test(src) &&
        !/^https:\/\/encrypted-tbn[0-9]?\.gstatic\.com\//.test(src)) continue;
    if (src.length>260000 || seen.has(src)) continue;
    supported++;
    const source=publisher(image);
    if (!source) continue;
    seen.add(src);
    results.push({source,src});
  }
  return {results,visible,sized,supported};
}

function navigationError(url) {
  if(url.hostname==='consent.google.com') return 'consent';
  if(url.hostname==='www.google.com' && /^\/sorry(?:\/|$)/.test(url.pathname)) return 'challenge';
  return 'redirect';
}

async function lookup(browser, name, pageNumber) {
  const context = await browser.newContext({locale:'it-IT',serviceWorkers:'block',acceptDownloads:false});
  try {
    // The first HTTP 200 can be an intermediate page. Keep failures from
    // subsequent main-frame loads even after goto has already resolved.
    const page=await context.newPage();
    let blocked, pending=0;
    const previews=new Map();
    await context.route('**/*',async route=>{
      const req=route.request();
      const main=req.isNavigationRequest() && req.frame()===page.mainFrame();
      if(!permitted(req)) {
        if(main) blocked??=navigationError(new URL(req.url()));
        return route.abort();
      }
      if(main) pending++;
      try {
        const response=await route.fetch({maxRedirects:0,timeout:6500});
        if(response.status()>=300 && response.status()<400){
          if(main){
            const location=response.headers().location;
            blocked??=location ? navigationError(new URL(location,req.url())) : 'redirect';
          }
          return route.abort();
        }
        if(main && !response.ok()){
          blocked??=response.status()===429?'limit':response.status()>=500?'network':'denied';
          return route.abort();
        }
        if(req.resourceType()==='image' && response.ok() && previews.size<100 &&
            /^https:\/\/encrypted-tbn[0-9]?\.gstatic\.com\//.test(req.url())){
          const bytes=await response.body();
          if(bytes.length<=195000) previews.set(req.url(),bytes.toString('base64'));
        }
        await route.fulfill({response});
      } catch(error) {
        if(main) blocked??=error.name==='TimeoutError'?'timeout':'network';
        await route.abort().catch(()=>{});
      } finally {if(main) pending--;}
    });
    const q=new URLSearchParams({q:name+' ritratto primo piano',udm:'2',hl:'it',safe:'active',start:String(pageNumber*50)});
    let response;
    try {
      response=await page.goto('https://www.google.com/search?'+q,{timeout:8500,waitUntil:'domcontentloaded'});
    } catch(error) {
      return {error:blocked || (error.name==='TimeoutError'?'timeout':'network')};
    }
    if(blocked) return {error:blocked};
    if(!response?.ok()) return {error:'denied'};
    const candidates=new Map();
    let visible=0,sized=0,supported=0;
    for(let i=0;i<7 && candidates.size<50;i++){
      await page.waitForTimeout(i===0?700:450);
      if(blocked) return {error:blocked};
      if(pending) continue;
      if (await page.locator('#captcha-form,iframe[src*="recaptcha"],form[action*="/sorry/"]').count())
        return {error:'challenge'};
      if (await page.locator('form[action*="consent.google"]').count()) return {error:'consent'};
      const batch=await page.evaluate(collect);
      visible=Math.max(visible,batch.visible);
      sized=Math.max(sized,batch.sized);
      supported=Math.max(supported,batch.supported);
      for(const row of batch.results)
        if(candidates.size<50 && !candidates.has(row.src)) candidates.set(row.src,row);
      if (i<6) await page.evaluate(()=>window.scrollBy(0,innerHeight*.8));
    }
    if(blocked) return {error:blocked};
    if(pending) return {error:'timeout'};
    const rows=[];
    for(const {source,src} of candidates.values()) {
      if(src.startsWith('data:')) {
        rows.push({source,image:src.slice(src.indexOf(',')+1)});
      } else {
        const image=previews.get(src);
        if(image && image.length<=260000) rows.push({source,image});
      }
    }
    const error=rows.length?null:!visible?'noImages':!sized?'small':!supported?'unsupported':
      !candidates.size?'noSource':'download';
    return {rows,error};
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
