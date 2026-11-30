// Node 24. Uses only local, synthetic API responses and a disposable Chromium profile.
import {createServer} from 'vite';
import vueJsx from '@vitejs/plugin-vue-jsx';
import {spawn} from 'node:child_process';
import {existsSync} from 'node:fs';
import {mkdtemp,rm} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import {tmpdir} from 'node:os';
import {dirname,join,resolve} from 'node:path';
import assert from 'node:assert/strict';
const root=fileURLToPath(new URL('../',import.meta.url));
const chrome=process.env.CHROME_PATH||['C:/Program Files/Google/Chrome/Application/chrome.exe','/usr/bin/chromium','/usr/bin/google-chrome','/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'].find(existsSync);
if(!chrome)throw Error('Set CHROME_PATH to a locally installed Chromium executable.');
const temp=await mkdtemp(join(tmpdir(),'mcm-opt-ui-'));
const stub=join(root,'tests/chart-split-browser-stubs.mjs');
let server,browser,timer,finish,fail;
const result=new Promise((res,rej)=>{finish=res;fail=rej;});
try{
  server=await createServer({root,configFile:false,cacheDir:join(temp,'vite'),clearScreen:false,
    resolve:{alias:{'@/client/api':stub,'@/locales':stub}},optimizeDeps:{noDiscovery:true,include:['vue']},
    plugins:[vueJsx(),{name:'mock-result-only',configureServer(s){s.middlewares.use(async(req,res,next)=>{
      if(req.url==='/__result'&&req.method==='POST'){const chunks=[];for await(const chunk of req)chunks.push(chunk);res.end('ok');finish(Buffer.concat(chunks).toString());return;}
      if(req.url?.includes('MaiChartManagerServlet')||req.url?.startsWith('/mock/')){res.statusCode=500;res.end('Unexpected network call');fail(Error('Unexpected network request instead of fixture mock'));return;}
      next();
    });}}],server:{host:'127.0.0.1',port:0,strictPort:true,open:false,hmr:false}});
  await server.listen();const url=new URL('tests/chart-split-output.fixture.html',server.resolvedUrls.local[0]);
  browser=spawn(chrome,['--headless','--disable-gpu','--disable-background-networking','--disable-extensions','--disable-component-update','--no-first-run','--user-data-dir='+join(temp,'profile'),url.href],{stdio:'ignore'});
  browser.once('error',fail);browser.once('exit',code=>fail(Error('Chromium exited before fixture completed: '+code)));
  timer=setTimeout(()=>fail(Error('Timed out waiting for fixture result')),60000);
  assert.equal(await result,'PASS');console.log('PASS: mocked output, path confirmation, conflicts, real frame progress and GET-only completion of a hanging installation.');
}finally{
  clearTimeout(timer);
  if(browser?.pid && browser.exitCode===null && browser.signalCode===null){await new Promise(resolve=>{browser.once('exit',resolve);browser.kill();});}
  await server?.close();if(dirname(resolve(temp))===resolve(tmpdir()))await rm(temp,{recursive:true,force:true,maxRetries:5,retryDelay:250});
}
