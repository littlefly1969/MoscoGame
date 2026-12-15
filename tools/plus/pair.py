#!/usr/bin/env python3
"""MoscoGame · assiste il primo accesso sul PC dell'organizzatore (Python 3.9+)."""
import getpass
import hmac
import http.client
import json
import re
import sys
import time
import warnings
import webbrowser
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import parse_qs, urlsplit

AUTHORIZE = "https://auth.openai.com/api/accounts/authorize"
DYNAMIC = "dynamic_agent_client"
REQUIRED = {"openid", "offline_access", "resource.invoke", "chatgpt.tokens.use.direct"}
MAX_BODY = 32768
FINISH_ERRORS = (
    "Autorizzazione OpenAI non completata.",
    "Il piano ChatGPT non ha concesso i permessi di generazione richiesti.",
    "Nessun modello ChatGPT disponibile o catalogo non raggiungibile.",
    "Salvataggio del profilo ChatGPT non riuscito.",
    "Tempo di collegamento ChatGPT esaurito.",
    "Profilo OpenAI non associabile. Verifica l’account o revoca prima il collegamento precedente.",
    "Servizio ChatGPT del server non disponibile.",
)


class PairError(Exception):
    """Only these fixed messages should reach the terminal."""


def origin(value):
    # Accept a public DNS name (or localhost) and optional port, never a path or userinfo.
    if not re.fullmatch(r"https://[a-zA-Z0-9.-]+(?::[0-9]{1,5})?/?", value):
        raise PairError("Indica solo l’origine HTTPS della tua regia.")
    parsed = urlsplit(value)
    if parsed.port == 0 or not parsed.hostname:
        raise PairError("Indirizzo della regia non valido.")
    return "https://" + parsed.netloc.lower()


def post(base, action, ticket, body):
    # HTTPSConnection never follows a redirect with the bearer header.
    # The worker allows 45 seconds for the exchange and the API waits up to 50.
    server = http.client.HTTPSConnection(urlsplit(base).netloc, timeout=65 if action == "finish" else 30)
    try:
        server.request("POST", "/api/chat/server/" + action, json.dumps(body).encode(), {
            "Content-Type": "application/json", "Authorization": "Bearer " + ticket, "X-Mosco": "1"})
        response = server.getresponse()
        if response.status in (401, 403, 410):
            raise PairError("Codice scaduto, revocato o non valido. Generane uno nuovo nella regia.")
        if action == "finish" and response.status != 200:
            # Never display arbitrary provider errors, HTML, callback URLs or tokens.
            raw = response.read(MAX_BODY + 1)
            try:
                body = json.loads(raw) if len(raw) <= MAX_BODY else None
            except (ValueError, RecursionError):
                body = None
            if isinstance(body, dict) and body.get("error") in FINISH_ERRORS:
                raise PairError(body["error"] + " Controlla lo stato in regia prima di riprovare.")
            if response.status != 409:
                raise PairError(f"Conferma del server non ricevuta (HTTP {response.status}). Controlla lo stato in regia.")
        if response.status == 409:
            raise PairError("Collegamento già in uso o cambiato. Controlla l’account nella regia.")
        if response.status != 200:
            raise PairError("La regia non ha completato la richiesta. Controlla lo stato prima di riprovare.")
        raw = response.read(MAX_BODY + 1)
        if len(raw) > MAX_BODY:
            raise PairError("Risposta della regia troppo lunga.")
        result = json.loads(raw)
        if not isinstance(result, dict):
            raise PairError("Risposta della regia non valida.")
        return result
    except (OSError, http.client.HTTPException) as error:
        if action == "finish":
            raise PairError("Conferma del server non ricevuta. Controlla lo stato in regia prima di riprovare.") from error
        raise PairError("Regia non raggiungibile. Verifica dominio e rete.") from error
    finally:
        server.close()


def fields(query):
    data = parse_qs(query, keep_blank_values=True, max_num_fields=32, errors="strict")
    if any(len(values) != 1 for values in data.values()):
        raise ValueError("Duplicati")
    return {key: values[0] for key, values in data.items()}


def validate_url(url, host):
    if (not isinstance(url, str) or not url.startswith(AUTHORIZE + "?") or not url.isascii()
            or not url.isprintable() or any(ch in url for ch in "#\\ \"'<>")):
        raise PairError("Indirizzo di autorizzazione non valido.")
    params = fields(urlsplit(url).query)
    if (params.get("redirect_uri") != "http://" + host + "/auth/callback"
            or params.get("response_type") != "code"
            or params.get("resource") != "https://api.openai.com/v1"
            or not REQUIRED.issubset(params.get("scope", "").split())
            or params.get("code_challenge_method") != "S256"
            or not re.fullmatch(r"[a-zA-Z0-9_-]{43}", params.get("code_challenge", ""))
            or not re.fullmatch(r"[a-zA-Z0-9_-]{1,200}", params.get("client_id", ""))
            or not all(re.fullmatch(r"[a-zA-Z0-9_-]{32,128}", params.get(k, "")) for k in ("nonce", "state"))):
        raise PairError("Parametri di autorizzazione non validi.")
    return params["state"], params["client_id"]


def callback(hosts, target, expected_host, state, client):
    if hosts != [expected_host] or not target.startswith("/auth/callback?") or "#" in target:
        raise ValueError("Destinazione inattesa")
    params = fields(urlsplit(target).query)
    if not hmac.compare_digest(params.get("state", "").encode(), state.encode()):
        raise ValueError("Stato inatteso")
    if "error" in params:
        return None
    code = params.get("code", "")
    issued = params.get("client_id", client)
    if (not 1 <= len(code) <= 4096 or not code.isprintable() or not code.isascii()
            or not re.fullmatch(r"[a-zA-Z0-9_-]{1,200}", issued) or issued == DYNAMIC
            or (client != DYNAMIC and client != issued)):
        raise ValueError("Dati mancanti")
    return {"state": state, "code": code, "clientId": issued}


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass  # The request line contains a one-use authorization code.

    def do_GET(self):
        try:
            self.server.result = callback(self.headers.get_all("Host"), self.path, self.server.authority,
                                          self.server.state, self.server.client)
        except ValueError:
            self.send_error(400, "Richiesta non valida")
            return
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Content-Security-Policy", "default-src 'none'")
        self.end_headers()
        message = ("Risposta ricevuta sul PC. Lascia aperto il terminale e attendi la conferma di MoscoGame."
                   if self.server.result else "Autorizzazione interrotta. Torna al terminale.")
        self.wfile.write(message.encode())


class LocalReceiver(HTTPServer):
    allow_reuse_address = False

    def get_request(self):
        stream, address = super().get_request()
        stream.settimeout(3)
        return stream, address

    def handle_error(self, request, client_address):
        pass  # Do not log request data even on malformed requests.


def run(base):
    print("Regia da autorizzare", base)
    print("Usa solo il codice monouso generato dal TUO account su un server di fiducia.")
    with warnings.catch_warnings():
        warnings.simplefilter("error", getpass.GetPassWarning)
        ticket = getpass.getpass("Codice monouso MoscoGame (input nascosto) ")
    if not re.fullmatch(r"[a-zA-Z0-9_-]{43}", ticket):
        raise PairError("Occorre il codice monouso di 43 caratteri della regia.")

    deadline = time.monotonic() + 8 * 60
    with LocalReceiver(("127.0.0.1", 0), Handler) as server:
        server.authority = "127.0.0.1:" + str(server.server_port)
        start = post(base, "start", ticket, {"port": server.server_port})
        name, url = start.get("name"), start.get("url")
        if not isinstance(name, str) or not 1 <= len(name) <= 32 or not name.isprintable():
            raise PairError("Organizzatore non valido.")
        server.state, server.client = validate_url(url, server.authority)
        print(f"Organizzatore «{name}» su {base}")
        print("Il server conserverà il collegamento e potrà usare la quota del tuo piano ChatGPT.")
        if input("Conferma solo se dominio e organizzatore sono i tuoi. Scrivi SI ").strip() != "SI":
            raise PairError("Operazione annullata.")
        if not webbrowser.open(url, new=2):
            raise PairError("Non riesco ad aprire il browser. Esegui il programma sul PC con interfaccia grafica.")
        while not hasattr(server, "result"):
            server.timeout = deadline - time.monotonic()
            if server.timeout <= 0:
                raise PairError("Il PC non ha ricevuto una risposta valida dal browser. Usa lo stesso PC e un nuovo codice.")
            server.handle_request()
        if not server.result:
            raise PairError("Autorizzazione interrotta. Richiedi un nuovo codice per riprovare.")
        result = server.result
    print("Risposta ricevuta sul PC. Attendo la conferma del server MoscoGame…")
    linked = post(base, "finish", ticket, result)
    model = linked.get("model")
    if linked.get("linked") is not True or not isinstance(model, str) or not re.fullmatch(r"[a-zA-Z0-9_.-]{1,100}", model):
        raise PairError("Collegamento non confermato. Controlla lo stato nella regia.")
    print("ChatGPT collegato sul server. Modello", model)
    print("Premi «Controlla stato» nella regia. Puoi chiudere il terminale.")


if __name__ == "__main__":
    try:
        if len(sys.argv) > 2:
            raise PairError("Esegui il file Python con il solo indirizzo HTTPS della regia.")
        run(origin(sys.argv[1] if len(sys.argv) == 2 else input("Origine HTTPS della regia ").strip()))
    except PairError as error:
        sys.exit(str(error))
    except (KeyboardInterrupt, EOFError):
        sys.exit("Collegamento interrotto.")
    except Exception:
        sys.exit("Collegamento non riuscito. Controlla indirizzo, rete e stato della regia.")
