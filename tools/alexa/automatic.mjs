import { setTimeout as sleep } from 'node:timers/promises';
import { Echo, invoke, Notice, same, TransportError } from './echo.mjs';

const label = value => typeof value==='string' && value.length>0 && value.length<=200 &&
  !/[<>\p{Cc}\p{Cf}]/u.test(value) && !value.includes('://') && !/data:/i.test(value) && /[\p{L}\p{N}]/u.test(value);
const normalize = value => value.normalize('NFKD').replace(/\p{M}/gu,'').toLowerCase()
  .replace(/[^\p{L}\p{N}]+/gu,' ').trim();
const matches = (song,actual) => normalize(song.title)===normalize(actual.title) &&
  (!song.artist || normalize(song.artist)===normalize(actual.artist));

// The organizer supplies the title and artist. Only a music operation is possible.
// No voice command interpreter, login prompt, streaming URL or microphone is used.
export class PersonalEcho extends Echo {
  async apply(cmd,song,confirm) {
    if (!label(song?.title) || (!label(song.artist) && (cmd.command==='play' || song.artist!=='')) || !Number.isSafeInteger(song.durationMs) ||
        (cmd.command!=='stop' && song.durationMs<1) || song.durationMs>3600000) throw new Notice('Titolo o durata non validi.');
    if (cmd.command==='play') {
      if (this.active || cmd.positionMs!==0) throw new Notice('Echo già in uso.');
      const preparing=performance.now();
      const options=await invoke(this.remote,'getMusicProviders',[],3000);
      const provider=(Array.isArray(options)?options:options?.entities)?.find(p=>
        /^amazon\s*music(\s+unlimited)?$/i.test(p.displayName) && p.availability==='AVAILABLE' &&
        typeof p.id==='string' && p.id.length>0);
      if (!provider) throw new Notice('Amazon Music non disponibile per questo account Alexa.');
      const before=cmd.acceptPlaybackTitle ? await this.read(1300).catch(()=>undefined) : undefined;
      if (confirm && performance.now()-preparing>=800 && await confirm()!==0) throw new Notice('Avvio annullato dalla regia.');
      this.active={activity:cmd.activity,track:song};
      this.pauseConfirmed=false;
      this.inFlight=true;
      try { await invoke(this.remote,'playMusicProvider',[this.serial,provider.id,song.title+' '+song.artist],7000); }
      catch (issue) { if (!(issue instanceof TransportError)) throw issue; }
      const end=performance.now()+15000;
      let paused, since, first, observedAt;
      do {
        if (confirm?.superseded) return null;
        const remaining=end-performance.now();
        if (remaining<100) break;
        let actual;
        try { actual=await this.read(Math.min(1000,remaining)); } catch {}
        if (actual?.state==='PLAYING' && !actual.muted && actual.durationMs-actual.positionMs>=song.durationMs) {
          const original=matches(song,actual);
          let confirmed=original && actual.positionMs<=2000;
          if (!original && cmd.acceptPlaybackTitle && actual.positionMs<=4000 && label(actual.title) &&
              (!actual.artist || label(actual.artist)) && !(before?.id===actual.id && before?.queue===actual.queue)) {
            if (!first || !same(first,actual) || actual.positionMs<first.positionMs) {
              first=actual.positionMs<=2000 ? actual : undefined;
              observedAt=performance.now();
            } else {
              const delta=performance.now()-observedAt, advance=actual.positionMs-first.positionMs;
              confirmed=delta>=400 && advance>=200 && advance<=delta+1000;
            }
          } else first=undefined;
          if (confirmed) {
            this.active.track=actual;
            this.inFlight=false;
            return {state:'playing',positionMs:actual.positionMs,
              ...(!original && {playbackTitle:actual.title,playbackArtist:actual.artist})};
          }
        } else first=undefined;
        if (actual?.state==='PAUSED' && !actual.muted && matches(song,actual) && actual.positionMs<=1000 &&
            actual.durationMs-actual.positionMs>=song.durationMs) {
          if (!paused || paused.id!==actual.id || paused.queue!==actual.queue || paused.provider!==actual.provider ||
              paused.positionMs!==actual.positionMs || paused.durationMs!==actual.durationMs) since=performance.now();
          else if (performance.now()-since>=1000) await this.recover(actual,0,confirm);
          paused=actual;
        } else paused=undefined;
        await sleep(end-performance.now()>13000?175:480);
      } while(performance.now()<end);
      throw new Notice('Alexa non ha confermato il brano richiesto.');
    }
    if (cmd.command==='stop') {
      if (this.active) await this.silence();
      else {
        const actual=await this.read();
        if (actual.state==='PLAYING') {
          if (!matches(song,actual)) throw new Notice('Controlla manualmente il dispositivo.');
          await this.send('pause');
          if ((await this.read()).state!=='PAUSED') throw new Notice('Pausa non confermata.');
        }
      }
      this.active=undefined;
      return {state:'stopped',positionMs:0};
    }
    if (!this.active) {
      const current=await this.read();
      if (cmd.command==='listen' || current.state!=='PAUSED' || !matches(song,current))
        throw new Notice('Ripristina la traccia originale prima della ripresa.');
      if (cmd.command==='pause') return super.apply(cmd,current,confirm);
      this.active={activity:cmd.activity,track:current};
    }
    if (!matches(song,this.active.track)) throw new Notice('Brano cambiato.');
    return super.apply(cmd,this.active.track,confirm);
  }
}
