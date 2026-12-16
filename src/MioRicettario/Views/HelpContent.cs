namespace MioRicettario.Views;

/// <summary>Guida dentro l'app (HTML). I link esterni si aprono nel browser del telefono.</summary>
internal static class HelpContent
{
    public const string Html = """
<!DOCTYPE html>
<html lang="it"><head>
<meta name="viewport" content="width=device-width, initial-scale=1">
<style>
  body { font-family: sans-serif; font-size: 16px; line-height: 1.5; color: #2A211D; background: #FFFBF6; margin: 0; padding: 12px 16px 48px; }
  h1 { color: #C8452E; font-size: 22px; }
  h2 { color: #C8452E; font-size: 18px; margin-top: 28px; border-bottom: 1px solid #EADBD0; padding-bottom: 4px; }
  ol, ul { padding-left: 22px; }
  li { margin: 6px 0; }
  code { background: #FFF1C7; padding: 1px 5px; border-radius: 4px; font-size: 14px; word-break: break-all; }
  a { color: #9E3220; font-weight: bold; }
  .box { background: #FFF1C7; border-left: 4px solid #F2A900; padding: 8px 12px; border-radius: 6px; margin: 10px 0; }
  .toc a { display: block; margin: 4px 0; }
  @media (prefers-color-scheme: dark) { body { background:#151312; color:#F3ECE7 } code, .box { background:#3B3431 } a { color:#F2A900 } }
</style></head><body>
<h1>Guida di MioRicettario</h1>
<div class="toc">
  <a href="#google">1. Collegare Google Drive (sincronizzazione)</a>
  <a href="#condiviso">2. Ricettario di famiglia (codice di invito)</a>
  <a href="#spesa">Lista della spesa e dettatura</a>
  <a href="#ai">3. Lettura con l'AI (facoltativa)</a>
  <a href="#social">4. Instagram e Facebook</a>
  <a href="#whatsapp">5. Ricette da una chat WhatsApp</a>
  <a href="#controllo">6. Doppioni e ricette da rivedere</a>
  <a href="#foto">7. Foto della ricetta e dei passaggi</a>
</div>

<h2 id="google">1. Collegare Google Drive</h2>
<p>Serve un <b>Client ID</b> gratuito, da creare una sola volta su Google Cloud dal PC (è più comodo che dal telefono).</p>
<ol>
  <li>Apri <a href="https://console.cloud.google.com/projectcreate">Google Cloud → Nuovo progetto</a>, chiamalo <code>MioRicettario</code> e premi <b>Crea</b>.</li>
  <li>Apri <a href="https://console.cloud.google.com/apis/library/drive.googleapis.com">Google Drive API</a> (con il progetto appena creato selezionato in alto) e premi <b>Abilita</b>.</li>
  <li>Apri <a href="https://console.cloud.google.com/auth/overview">Google Auth Platform</a> e premi <b>Inizia</b>: nome app <code>MioRicettario</code>, la tua email, pubblico <b>Esterno</b>, accetta e <b>Crea</b>.</li>
  <li>In <a href="https://console.cloud.google.com/auth/scopes">Accesso ai dati</a> premi <b>Aggiungi o rimuovi ambiti</b> e seleziona <code>openid</code>, <code>.../auth/userinfo.email</code> e <code>.../auth/drive.file</code>. Per il ricettario condiviso aggiungi anche <code>.../auth/drive</code>. Salva.</li>
  <li>In <a href="https://console.cloud.google.com/auth/audience">Pubblico</a> premi <b>Pubblica app</b> (stato «In produzione»). Se resta «Test», Google ti scollega ogni 7 giorni.</li>
  <li>In <a href="https://console.cloud.google.com/auth/clients">Client</a> premi <b>Crea client</b>:
    <ul>
      <li>Tipo di applicazione: <b>iOS</b> (anche se il telefono è Android: è l'unico tipo che permette di tornare nell'app senza librerie Google aggiuntive)</li>
      <li>ID pacchetto (Bundle ID): <code>com.gennaro.mioricettario</code></li>
    </ul>
    Premi <b>Crea</b> e copia l'<b>ID client</b> (finisce con <code>.apps.googleusercontent.com</code>).</li>
  <li>Nell'app vai in <b>Impostazioni → Sincronizzazione Google Drive</b>, incolla l'ID nel campo <b>Client ID Google</b>, premi <b>Salva</b> e poi <b>Accedi con Google</b>.</li>
</ol>
<div class="box">Se dopo l'accesso Google non torna nell'app, inserisci l'ID nel codice: nel file <code>src/MioRicettario/GoogleOAuthConfig.cs</code> scrivi la parte prima di <code>.apps.googleusercontent.com</code> al posto di <code>inserisci-qui-il-tuo-client-id</code> e ricompila. Il Client ID di tipo iOS non è un dato segreto.</div>

<h2 id="condiviso">2. Ricettario di famiglia</h2>
<p>Due persone usano lo stesso ricettario e la stessa lista della spesa, ognuna con il suo account Google. Chi viene invitato usa il Google Drive e l'AI di chi invita.</p>
<p><b>Chi invita</b> (una volta sola: ambito <code>.../auth/drive</code> aggiunto come al punto 4 qui sopra):</p>
<ol>
  <li>Impostazioni → <b>Ricettario di famiglia</b> → scrivi il Gmail dell'altra persona → <b>Crea invito e codice</b>.</li>
  <li>Se l'app lo chiede, accedi di nuovo a Google e accetta l'avviso «app non verificata» (<b>Avanzate → Vai a MioRicettario</b>).</li>
  <li>Tocca <b>Invia il codice</b> e mandalo su WhatsApp o SMS. Il codice vale 14 giorni.</li>
</ol>
<p><b>Chi è invitato</b>:</p>
<ol>
  <li>Installa l'app dal link nel messaggio.</li>
  <li>Copia il messaggio ricevuto, poi Impostazioni → <b>🔑 Ho un codice di invito</b>: il messaggio viene incollato da solo. Tocca <b>Attiva</b>.</li>
  <li>Accedi con l'account Google a cui è arrivato l'invito. Fine: ricette, lista della spesa e AI sono quelle di chi ti ha invitato.</li>
</ol>
<p>Se non vuoi usare l'AI di chi ti ha invitato, in <b>Lettura ricette con l'AI</b> spegni «Usa l'AI di chi mi ha invitato» e inserisci la tua chiave.</p>

<h2 id="menu">Menu</h2>
<ul>
  <li>Scheda <b>Menu</b> → <b>Nuovo menu</b> (es. «Natale»): scegli occasione (pranzo, cena…), data, numero di persone e una descrizione.</li>
  <li><b>Aggiungi ricette</b>: spunta tutte quelle che servono. Vengono raggruppate per portata (antipasti, primi, secondi, dolci).</li>
  <li>Le ricette con le porzioni indicate si calcolano per le persone del menu; con il pulsante accanto a ogni ricetta cambi porzioni o dose (×2, ×3…).</li>
  <li><b>Spesa del menu</b>: tutti gli ingredienti sommati e divisi per reparto, più le cose extra (es. spumante). Spunta quello che hai, poi condividila o <b>copiala nella lista della spesa</b> di casa.</li>
  <li>Da una ricetta: menu ⋮ → <b>Aggiungi a un menu</b>. Con il ricettario di famiglia i menu sono condivisi.</li>
</ul>

<h2 id="spesa">Lista della spesa</h2>
<ul>
  <li>In una ricetta tocca <b>🛒 Spesa</b>: gli ingredienti vengono aggiunti per le porzioni scelte, sommando quelli già in lista (es. 300 g + 200 g di farina = 500 g).</li>
  <li>Dall'elenco ricette: <b>☑ Seleziona</b>, scegli più ricette e <b>Azioni → 🛒 Aggiungi alla spesa</b>.</li>
  <li>Nella scheda <b>Spesa</b> scrivi altre cose (anche più insieme: «latte, 2 kg patate, pane») o tocca <b>🎤</b> e parla: «aggiungi due litri di latte, il pane e mezzo chilo di macinato».</li>
  <li>Tenendo premuta l'icona dell'app trovi <b>🎤 Spesa a voce</b>: puoi trascinarla sulla schermata Home.</li>
  <li>Tocca una voce per spuntarla; dal menu ⋮ togli le voci spuntate o svuota la lista. Con il ricettario di famiglia la lista è la stessa sui due telefoni.</li>
</ul>

<h2 id="ai">3. Lettura con l'AI</h2>
<p>Senza AI l'app usa regole gratuite. L'AI legge meglio le didascalie scritte in modo libero.</p>
<ul>
  <li><b>Google Gemini</b> (ha un livello gratuito): crea la chiave su <a href="https://aistudio.google.com/apikey">Google AI Studio</a>.</li>
  <li><b>Anthropic Claude</b>: crea la chiave su <a href="https://platform.claude.com/settings/keys">Claude Console</a>. Serve credito prepagato: l'abbonamento Pro a Claude non include l'uso dell'API.</li>
  <li><b>OpenAI</b>: crea la chiave su <a href="https://platform.openai.com/api-keys">OpenAI Platform</a> (credito prepagato).</li>
</ul>
<p>Poi Impostazioni → <b>Lettura ricette con l'AI</b>: scegli il servizio, incolla la chiave, premi <b>Prova</b>.</p>

<h2 id="social">4. Instagram e Facebook</h2>
<ul>
  <li>Dal post premi <b>Condividi → MioRicettario</b> (o copia il link e usa <b>+ → Incolla link</b>).</li>
  <li>Se il testo non viene letto: Impostazioni → <b>Instagram e Facebook</b> → accedi con email/telefono e password. Non usare «Accedi con Facebook» dentro Instagram: Facebook lo blocca nelle app (errore 400).</li>
  <li>In alternativa copia il testo del post e incollalo in <b>Mostra/modifica il testo della ricetta</b>.</li>
</ul>

<h2 id="whatsapp">5. Ricette da una chat WhatsApp</h2>
<ol>
  <li>Nella chat: <b>⋮ → Altro → Esporta chat → Senza media</b>.</li>
  <li>Scegli <b>MioRicettario</b>: vedrai i link e le ricette scritte trovate; quelle già presenti sono deselezionate.</li>
  <li>Premi <b>Importa selezionate</b>.</li>
</ol>

<h2 id="controllo">6. Doppioni e ricette da rivedere</h2>
<p>Impostazioni → <b>Controllo ricettario</b>:</p>
<ul>
  <li><b>Doppioni</b>: ricette con lo stesso link o con titolo e ingredienti simili. Scegli quale tenere e premi <b>Unisci</b>, oppure <b>Non sono doppioni</b>.</li>
  <li><b>Da rivedere</b>: ricette senza portata/tipologia, con preparazioni non separate o importate con una versione precedente. <b>Sistema</b> le corregge senza connessione; <b>Rileggi dalla fonte</b> le riscarica (preferiti, note e categorie scelte restano).</li>
</ul>
<p>Per cambiare portate, tipologie ed etichette: Impostazioni → <b>Categorie ed etichette</b> (rinominare aggiorna anche le ricette). Per una sola ricetta: apri la ricetta → ✎.</p>
<h2 id="foto">7. Foto</h2>
<ul>
  <li><b>Foto principale</b>: nel dettaglio tocca la foto, oppure ⋮ → <b>Foto della ricetta</b> (galleria o fotocamera).</li>
  <li><b>Foto di un passaggio</b>: tocca <b>📷</b> accanto al passaggio. Compare sotto il testo e anche nel PDF.</li>
  <li>Le foto sono salvate dentro la ricetta: viaggiano con la sincronizzazione, i backup e la condivisione.</li>
</ul>
<p>I link toccati dentro un video (es. il profilo Instagram) si aprono nell'app di Instagram o Facebook. Tocca il nome dell'autore nel dettaglio per aprirne il profilo.</p>
</body></html>
""";
}
