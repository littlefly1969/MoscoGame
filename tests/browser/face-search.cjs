// Exercise the packaged browser and the extraction logic without any online search.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const {collect,permitted,lookup,verify,manualResource}=require(process.env.MOSCO_EXTRACTOR || '../../src/MoscoGame.Api/google-images.cjs');

async function manualPage(browser) {
  const session={}, urls=[];
  // A local, synthetic button stands in for the interactive page. No Internet traffic.
  const fixture={newContext:async options=>{
    const c=await browser.newContext({...options,offline:true});
    return {
      newPage:()=>c.newPage(),close:()=>c.close(),unrouteAll:opts=>c.unrouteAll(opts),
      route:(pattern,handle)=>c.route(pattern,route=>handle({
        request:()=>route.request(),abort:()=>route.abort(),
        fetch:async ()=>{
          urls.push(route.request().url());
          const step=urls.length;
          const code=[0,302,429,302,200][step];
          return {status:()=>code,ok:()=>code===200,headers:()=>({location:step===1?'/sorry/index':urls[0]})};
        },
        fulfill:options=>options.response?route.fulfill({contentType:'text/html',body:urls.length===2
          ? '<button style="width:200px;height:80px" onclick="location.href=\'/sorry/index?done=1\'">Test</button>'
          : '<a data-docid="item" href="https://example.org"><img></a><script>document.images[0].src=document.createElement("canvas").toDataURL("image/jpeg")</script>'})
          :route.fulfill(options)
      }))
    };
  }};
  try {
    assert.equal((await lookup(fixture,'Prova',0,session)).error,'challenge');
    assert.equal(urls.length,1);
    const screen=await verify(session,{action:'open'});
    assert.equal(screen.state,'waiting');
    assert.ok(screen.image.startsWith('/9j/'));
    const stale=await verify(session,{action:'click',frame:0,x:45,y:34});
    assert.equal(stale.state,'waiting');
    assert.equal(urls.length,2);
    const ok=await verify(session,{action:'click',frame:stale.frame,x:45,y:34});
    assert.equal(ok.state,'verified');
    assert.equal(ok.image,undefined);
    const recovered=await lookup(fixture,'Prova',0,session);
    assert.equal(recovered.rows.length,1);
    assert.equal(urls.length,4);
    assert.equal(urls[0],urls[3]);
    assert.equal((await verify(session,{action:'open'})).state,'expired');
  } finally {await session.context?.close();}
}

// A 200 document can start a second navigation after DOMContentLoaded.
// Exercise the real route handler and Chromium without contacting Google.
async function checkNavigation(browser,status,location,expected) {
  const context=await browser.newContext({offline:true});
  const urls=[];
  const fixture={newContext:()=>({
    newPage:()=>context.newPage(),
    close:()=>context.close(),
    route:(pattern,handle)=>context.route(pattern,route=>handle({
      request:()=>route.request(),
      abort:()=>route.abort(),
      fetch:async options=>{
        urls.push(route.request().url());
        assert.equal(options.maxRedirects,0);
        const code=urls.length===1 ? 200 : status;
        if(!code) throw Error('offline');
        return {status:()=>code,ok:()=>code===200,headers:()=>({location})};
      },
      fulfill:()=>route.fulfill({contentType:'text/html',body:urls.length===1
        ? '<script>setTimeout(()=>location.replace(location.href+"&second=1"),100)</script>'
        : '<p>End</p>'})
    }))
  })};
  const result=await lookup(fixture,'Prova',0);
  assert.equal(result.error,expected);
  assert.equal(urls.length,2);
  assert.equal(urls[1],urls[0]+"&second=1");
}
async function run(){
  const allowed=url=>permitted({url:()=>url,method:()=>'GET',isNavigationRequest:()=>false,resourceType:()=>'image'});
  assert.equal(allowed('https://encrypted-tbn0.gstatic.com/images?id=test'),true);
  for(const url of ['http://127.0.0.1/','https://encrypted-tbn0.gstatic.com.example.org/',
                    'https://admin@www.google.com/','https://www.google.com:444/','https://example.com/'])
    assert.equal(allowed(url),false);
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
  try {
    const resource=url=>manualResource({url:()=>url,method:()=>'POST'});
    assert.ok(resource('https://www.google.com/recaptcha/api2/test'));
    for (const url of ['https://www.google.com/search','http://www.google.com/recaptcha/',
      'https://accounts.google.com/recaptcha/','https://www.google.com.example.org/recaptcha/'])
      assert.equal(resource(url),false);
    await manualPage(browser);
    const page=await browser.newPage({offline:true});
    await page.evaluate(async ()=>{
      const canvas=document.createElement('canvas');
      canvas.width=canvas.height=200;
      const ctx=canvas.getContext('2d');
      for(const [color,url] of [['blue','https://example.org/a'],['blue','https://example.org/duplicate'],
        ['red','https://www.google.com/imgres?imgrefurl=https%3A%2F%2Fexample.org%2Fb'],['green','javascript:alert(1)']]){
        ctx.fillStyle=color;
        ctx.fillRect(0,0,200,200);
        const link=document.body.appendChild(document.createElement('a'));
        link.href=url;
        const img=link.appendChild(new Image());
        img.src=canvas.toDataURL('image/jpeg');
        await img.decode();
      }
    });
    await page.evaluate(async ()=>{
      const card=document.body.appendChild(document.createElement('div'));
      card.dataset.docid='one';
      card.innerHTML='<a href="https://www.google.com/search?udm=2" role="button" jsname="open" data-ved="test"><img></a><a href="https://example.org/c">Fonte</a>';
      const canvas=document.createElement('canvas');
      canvas.width=145;
      canvas.height=205;
      const img=card.querySelector('img');
      img.src=canvas.toDataURL('image/jpeg');
      await img.decode();
      const other=document.body.appendChild(card.cloneNode(true));
      other.dataset.docid='two';
      other.lastChild.remove();
      canvas.width=199;
      other.querySelector('img').src=canvas.toDataURL('image/jpeg');
      await other.querySelector('img').decode();
    });
    const {results}=await page.evaluate(collect);
    assert.deepEqual(results.map(x=>x.source),['https://example.org/a','https://example.org/b','https://example.org/c']);
    await checkNavigation(browser,302,'https://consent.google.com/m','consent');
    await checkNavigation(browser,302,'/sorry/index','challenge');
    await checkNavigation(browser,302,'https://example.org/','redirect');
    await checkNavigation(browser,403,null,'denied');
    await checkNavigation(browser,429,null,'limit');
    await checkNavigation(browser,0,null,'network');
    console.log('OK: anteprime del browser, ordine, doppioni e origini.');
  } finally {await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
