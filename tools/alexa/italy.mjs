import AlexaRemote from 'alexa-remote2';

// alexa-remote2 9.0.0 hard-codes de-DE for PlaySearchPhrase. Apply the
// Italian locale before Alexa validates the operation, never after validation.
export class ItalianRemote extends AlexaRemote {
  httpsGet(...args) {
    if (args[0]==='/api/behaviors/operation/validate' && args[2]?.method==='POST') {
      const request=JSON.parse(args[2].data);
      if (request.type==='Alexa.Music.PlaySearchPhrase') {
        const payload=JSON.parse(request.operationPayload);
        payload.locale='it-IT';
        request.operationPayload=JSON.stringify(payload);
        args[2]={...args[2],data:JSON.stringify(request)};
      }
    }
    return this.transport(...args);
  }
  transport(...args) {return super.httpsGet(...args);}
}
