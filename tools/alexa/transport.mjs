import { randomBytes, createCipheriv, createDecipheriv } from 'node:crypto';
import { readFileSync, writeFileSync, renameSync, existsSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { invoke } from './echo.mjs';
import { originOf } from './bridge.mjs';

export class Revoked extends Error {}

export function control(origin, token, request = fetch) {
  const base = originOf(origin);
  if (!/^[\w-]{43}$/.test(token)) throw new Error('Invalid ticket');
  return async (operation, body = {}) => {
    if (!['identify', 'activate', 'listen', 'ack'].includes(operation)) throw new Error();
    const res = await request(base + '/api/echo/' + operation, {
      method: 'POST', redirect: 'error', signal: AbortSignal.timeout(operation === 'listen' ? 23000 : 7000),
      headers: { Authorization: 'Bearer ' + token, 'Content-Type':'application/json', 'X-Mosco':'1' },
      body: JSON.stringify(body)
    });
    if (res.status === 401) throw new Revoked();
    if (!res.ok) throw new Error();
    return res.json();
  };
}

// A manual remote has no catalog or game event input and never reads the queue.
export async function forward(remote,serial,job,post) {
  if (!/^[a-f0-9]{32}$/.test(job?.requestId)) throw new Error();
  let accepted = false;
  if (['play','pause','next','previous'].includes(job.action)) {
    try {
      await invoke(remote,'sendCommand',[serial,job.action,null],6000);
      accepted = true;
    } catch { /* Delivery is uncertain. Do not retry. */ }
  }
  await post('ack',{requestId:job.requestId,accepted});
}

export function storage(data,keys) {
  const file=join(data,'profile.bin'),keyfile=join(keys,'key');
  function key() { return readFileSync(keyfile); }
  return {
    exists:()=>existsSync(file),
    read() {
      const buf=readFileSync(file);
      const decipher=createDecipheriv('aes-256-gcm',key(),buf.subarray(0,12));
      decipher.setAuthTag(buf.subarray(12,28));
      return JSON.parse(Buffer.concat([decipher.update(buf.subarray(28)),decipher.final()]).toString());
    },
    save(profile) {
      if (!existsSync(keyfile) && !existsSync(file))
        writeFileSync(keyfile,randomBytes(32),{mode:0o600,flag:'wx'});
      const iv=randomBytes(12);
      const cipher=createCipheriv('aes-256-gcm',key(),iv);
      const bytes=Buffer.concat([cipher.update(JSON.stringify(profile)),cipher.final()]);
      const tmp=file+'.tmp';
      rmSync(tmp,{force:true});
      writeFileSync(tmp,Buffer.concat([iv,cipher.getAuthTag(),bytes]),{mode:0o600,flag:'wx',flush:true});
      renameSync(tmp,file);
    },
    erase() {
      for (const f of [file,file+'.tmp',keyfile]) rmSync(f,{force:true});
    }
  };
}
