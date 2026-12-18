// Exercise the packaged browser and the extraction logic without any online search.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const {collect,permitted}=require(process.env.MOSCO_EXTRACTOR || '../../src/MoscoGame.Api/google-images.cjs');
async function run(){
  const allowed=url=>permitted({url:()=>url,method:()=>'GET',isNavigationRequest:()=>false,resourceType:()=>'image'});
  assert.equal(allowed('https://encrypted-tbn0.gstatic.com/images?id=test'),true);
  for(const url of ['http://127.0.0.1/','https://encrypted-tbn0.gstatic.com.example.org/',
                    'https://admin@www.google.com/','https://www.google.com:444/','https://example.com/'])
    assert.equal(allowed(url),false);
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
  try {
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
    console.log('OK: anteprime del browser, ordine, doppioni e origini.');
  } finally {await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
