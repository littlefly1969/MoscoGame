// Temporary, logged-out browser for one batch. Only Google-hosted previews are decoded.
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

const viewport={width:480,height:740};
const checkSelector='#captcha-form,iframe[src*="recaptcha"],form[action*="/sorry/"]';
const isCheck=u=>u.origin==='https://www.google.com' && !u.username && !u.password &&
  /^\/sorry\/(index|captcha)?$/.test(u.pathname);
const isResult=(u,query)=>u.origin==='https://www.google.com' && !u.username && !u.password &&
  u.pathname==='/search' && u.searchParams.get('q')===query && u.searchParams.get('udm')==='2';

// Only a human at the console can interact with the verification page.
// No arbitrary address, keyboard, JS, cookies or response tokens cross the socket.
function manualResource(req) {
  const u=new URL(req.url());
  if(u.protocol!=='https:' || u.port || u.username || u.password ||
     !['GET','POST'].includes(req.method())) return false;
  return u.pathname.startsWith('/recaptcha/') &&
    ['www.google.com','www.gstatic.com','www.recaptcha.net','recaptcha.google.com'].includes(u.hostname);
}

async function routePage(job,route) {
  const req=route.request(), u=new URL(req.url());
  const main=req.isNavigationRequest() && req.frame()===job.page.mainFrame();
  const manual=job.manual;
  // Park the main frame locally until the operator explicitly opens the
  // challenge. Aborting a document races Chromium's internal error page.
  const park=()=>route.fulfill({status:200,contentType:'text/html',body:'<!doctype html><title>MoscoGame</title>'});
  const allowed=main
    ? (req.method()==='GET' && isResult(u,job.query)) || (manual && isCheck(u) && ['GET','POST'].includes(req.method()))
    : (!req.isNavigationRequest() && permitted(req)) || (manual && manualResource(req));
  function stop(url) {
    if(main) {
      job.blocked??=navigationError(url);
      if(isCheck(url)) {
        job.target=url.href;
        return park();
      }
    }
    return route.abort();
  }
  if(!allowed) return stop(u);
  if(main) job.pending++;
  try {
    const response=await route.fetch({maxRedirects:0,timeout:6500});
    const code=response.status();
    if(code>=300 && code<400) {
      const location=response.headers().location;
      if(!location) {
        if(main) job.blocked='redirect';
        return route.abort();
      }
      const dest=new URL(location,u);
      // A completed form can redirect only to this exact Images search.
      if(main && manual && isCheck(u) && isResult(dest,job.query) && [301,302,303].includes(code)) {
        job.returnTo=dest.href;
        return park();
      }
      return stop(dest);
    }
    if(main && !response.ok() && !(manual && isCheck(u) && code===429)){
      job.blocked??=code===429?'limit':code>=500?'network':'denied';
      return route.abort();
    }
    if(req.resourceType()==='image' && response.ok() && job.previews.size<100 &&
        /^https:\/\/encrypted-tbn[0-9]?\.gstatic\.com\//.test(req.url())){
      const bytes=await response.body();
      if(bytes.length<=195000) job.previews.set(req.url(),bytes.toString('base64'));
    }
    await route.fulfill({response});
  } catch(error) {
    if(main) job.blocked??=error.name==='TimeoutError'?'timeout':'network';
    await route.abort().catch(()=>{});
  } finally {if(main) job.pending--;}
}

async function readResults(job) {
  const {page,previews}=job;
  const candidates=new Map();
  let visible=0,sized=0,supported=0;
  for(let i=0;i<7 && candidates.size<50;i++){
    await page.waitForTimeout(i===0?700:450);
    if(job.blocked) return {error:job.blocked};
    if(job.pending) continue;
    if(await page.locator(checkSelector).count()) return {error:'challenge'};
    if(await page.locator('form[action*="consent.google"]').count()) return {error:'consent'};
    const batch=await page.evaluate(collect);
    visible=Math.max(visible,batch.visible);
    sized=Math.max(sized,batch.sized);
    supported=Math.max(supported,batch.supported);
    for(const row of batch.results)
      if(candidates.size<50 && !candidates.has(row.src)) candidates.set(row.src,row);
    if(i<6) await page.evaluate(()=>window.scrollBy(0,innerHeight*.8));
  }
  if(job.blocked) return {error:job.blocked};
  if(job.pending) return {error:'timeout'};
  const rows=[];
  for(const {source,src} of candidates.values()) {
    const image=src.startsWith('data:') ? src.slice(src.indexOf(',')+1) : previews.get(src);
    if(image && image.length<=260000) rows.push({source,image});
  }
  const error=rows.length?null:!visible?'noImages':!sized?'small':!supported?'unsupported':
    !candidates.size?'noSource':'download';
  return {rows,error};
}

async function clearPage(session) {
  const job=session.job;
  if(!job) return;
  session.job=null;
  await job.page.close().catch(()=>{});
  await session.context.unrouteAll({behavior:'wait'});
}

async function lookup(browser,name,pageNumber,session) {
  const context=session?.context || await browser.newContext({locale:'it-IT',serviceWorkers:'block',acceptDownloads:false,viewport});
  const query=name+' ritratto primo piano';
  try {
    if(session) {
      session.context=context;
      if(session.job?.verified && session.job.query===query && session.job.pageNumber===pageNumber) {
        try {return await readResults(session.job);}
        finally {await clearPage(session);}
      }
      await clearPage(session);
    }
    const page=await context.newPage();
    if(session) {
      page.on('popup',popup=>popup.close().catch(()=>{}));
      page.on('download',download=>download.cancel().catch(()=>{}));
    }
    const job={page,query,pageNumber,previews:new Map(),pending:0,manual:false,frame:0};
    if(session) session.job=job;
    await context.route('**/*',route=>routePage(job,route));
    const q=new URLSearchParams({q:query,udm:'2',hl:'it',safe:'active',start:String(pageNumber*50)});
    let result;
    try {
      await page.goto('https://www.google.com/search?'+q,{timeout:8500,waitUntil:'domcontentloaded'});
      result=await readResults(job);
    } catch(error) {
      result={error:job.blocked || (error.name==='TimeoutError'?'timeout':'network')};
    }
    if(session) {
      if(result.error==='challenge') job.expires=Date.now()+5*60*1000;
      else await clearPage(session);
    }
    return result;
  } finally {if(!session) await context.close();}
}

async function verify(session,{action,x,y,frame}) {
  const job=session.job;
  if(!job || !job.expires || Date.now()>=job.expires) return {state:'expired'};
  if(job.verified) return {state:'verified'};
  const {page}=job;
  const visit=async url=>{
    job.blocked=null;
    try {await page.goto(url,{waitUntil:'domcontentloaded',timeout:7000});}
    catch {if(!job.blocked && !job.returnTo) job.blocked='network';}
  };
  if(action==='open' && !job.manual) {
    job.manual=true;
    job.blocked=null;
    if(job.target) await visit(job.target);
    else if(isResult(new URL(page.url()),job.query)) await visit(page.url());
  }
  if(!job.manual) return {state:'expired'};
  const displayable=async()=>{
    const u=new URL(page.url());
    return isCheck(u) || (isResult(u,job.query) && await page.locator(checkSelector).count()>0);
  };
  if(['click','up','down'].includes(action) && frame===job.frame && job.frame>0 &&
      !job.pending && !job.returnTo && !job.blocked && await displayable()) {
    if(action==='click' && Number.isInteger(x) && x>=0 && x<viewport.width &&
        Number.isInteger(y) && y>=0 && y<viewport.height) await page.mouse.click(x,y);
    else if(action!=='click') await page.mouse.wheel(0,action==='down'?410:-410);
    await page.waitForTimeout(300);
  }
  if(job.returnTo) {
    const url=job.returnTo;
    job.returnTo=null;
    await visit(url);
  }
  if(job.blocked) return {state:job.blocked==='consent'?'consent':'unavailable'};
  if(job.pending) return {state:'loading'};
  if(!await displayable()) {
    if(isResult(new URL(page.url()),job.query) &&
       await page.evaluate(()=>!!document.querySelector('[data-docid],[data-lpage],[data-attrid="images universal"]') ||
         [...document.images].some(img=>img.naturalWidth>=112 && img.naturalHeight>=112 && img.getClientRects().length))) {
      job.verified=true;
      job.manual=false;
      return {state:'verified'};
    }
    return {state:'loading'};
  }
  const image=await page.screenshot({type:'jpeg',quality:84,timeout:3500});
  if(image.length>600000 || !await displayable()) return {state:'loading'};
  return {state:'waiting',image:image.toString('base64'),frame:(job.frame=require('node:crypto').randomInt(1,2147483647)),
    seconds:Math.max(0,Math.ceil((job.expires-Date.now())/1000))};
}

async function main(){
  const session={};
  const browser=await chromium.launch({headless:true,timeout:6000});
  let timer;
  try {
    for await(const line of require('node:readline').createInterface({input:process.stdin})) {
      clearTimeout(timer);
      const req=JSON.parse(line);
      let result;
      if(req.action) result=await verify(session,req);
      else {
        const {name,page}=req;
        if(typeof name!=='string'||!name.length||name.length>100||!Number.isInteger(page)||page<0||page>100) throw Error();
        result=await lookup(browser,name,page,session);
      }
      process.stdout.write(JSON.stringify(result)+'\n');
      const ttl=session.job?.expires && !session.job.verified ? session.job.expires-Date.now() : 5*60*1000;
      timer=setTimeout(()=>{
        process.stdin.destroy();
        browser.close().finally(()=>process.exit(0));
      },Math.max(1,ttl));
    }
  } finally {clearTimeout(timer);await browser.close();}
}
if(require.main===module) main().catch(()=>{process.exitCode=1;});
module.exports={lookup,permitted,collect,verify,manualResource};
