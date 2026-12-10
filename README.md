# MioRicettario

Ricettario personale per Android in .NET MAUI.

- **Si salva dal menu Condividi**: da Instagram, Giallo Zafferano, YouTube o Chrome scegli *Condividi → Salva nel ricettario*.
- **Legge ingredienti e procedimento** da Giallo Zafferano e dai siti che pubblicano i dati schema.org (quasi tutti), e dalle didascalie Instagram, con regole semplici gratuite e, se vuoi, con l'AI.
- **Mostra il video accanto alla ricetta**: in verticale il video sta sopra e il testo sotto; in orizzontale stanno affiancati.
- **Porzioni ricalcolate**, ingredienti da spuntare, **modalità cucina** (un passaggio alla volta, schermo sempre acceso), ricerca e preferiti.
- **Portate, tipologie ed etichette**: ad esempio Primi / Carne / #Natale. Vengono riconosciute in automatico all'importazione e si possono filtrare nella lista.
- **Importazione da chat WhatsApp**: trova link e ricette scritte in una chat esportata e le importa in blocco.
- **Più preparazioni per piatto** (frolla, crema, decorazione…): ognuna ha i suoi ingredienti e passaggi, rientrati sotto il proprio titolo. C'è anche una vista "Per parti", dove ogni preparazione appare come una piccola ricetta.
- **Condivisione di una ricetta**: come testo, come PDF stampabile, con la stampa diretta, oppure come file `.json` che un altro MioRicettario apre e aggiunge al suo ricettario.
- **Ricettario condiviso**: due account Google (per esempio tu e tua moglie) usano la stessa cartella e possono aggiungere ricette entrambi.
- **Sincronizzazione su Google Drive**, gratuita: un file JSON per ricetta nella cartella `MioRicettario` del tuo Drive.
- **Backup** esportabile e importabile in JSON.

## Struttura

```
MioRicettario.sln
src/MioRicettario.Core/     Logica senza UI (net10.0): modelli, importazione, parser, AI, sincronizzazione
src/MioRicettario/          App MAUI Android: pagine, ViewModel, SQLite, login Google, WebView
tests/MioRicettario.Core.Tests/   Test xUnit sulla libreria Core
```

| Cartella / file | Cosa fa |
|---|---|
| `Core/Import/SourceDetector.cs` | Riconosce il link condiviso (Instagram, Giallo Zafferano, YouTube, altro) |
| `Core/Import/JsonLdRecipeParser.cs` | Legge i dati schema.org/Recipe |
| `Core/Import/GialloZafferano.cs` | Toglie i numeri delle foto dai passaggi e recupera il video (HLS) |
| `Core/Text/RecipeTextParser.cs` | Regole per le didascalie Instagram e il testo libero |
| `Core/Text/IngredientScaler.cs` | Ricalcola le quantità quando cambiano le porzioni |
| `Core/Ai/AiRecipeExtractor.cs` | AI facoltativa: Gemini, Claude oppure OpenAI, con la tua chiave |
| `Core/Sync/SyncEngine.cs` | Sincronizzazione: vince la modifica più recente, ricetta per ricetta |
| `Core/Sync/GoogleDriveRemote.cs` | API REST di Google Drive (scope `drive.file`) |
| `App/Platforms/Android/MainActivity.cs` | Fa comparire l'app nel menu Condividi |
| `App/Services/InstagramWebViewReader.cs` | Legge la didascalia dei post Instagram con un WebView |

## Requisiti

- Visual Studio 2022 17.14 o successivo (oppure VS 2026), con il carico di lavoro **.NET MAUI**
- .NET 10 SDK
- Un telefono Android 7.0 o successivo (API 24), oppure l'emulatore

## Compilazione

1. Apri `MioRicettario.sln`.
2. Imposta `MioRicettario` come progetto di avvio e scegli il telefono o l'emulatore.
3. Premi F5.

Puoi anche compilare da riga di comando:

```powershell
dotnet build src/MioRicettario -f net10.0-android
dotnet test tests/MioRicettario.Core.Tests
```

Per creare l'APK da installare sul telefono:

```powershell
dotnet publish src/MioRicettario -f net10.0-android -c Release
```

L'APK firmato si trova in `src/MioRicettario/bin/Release/net10.0-android/publish/`.

## Configurare Google Drive (una volta sola, gratis)

Il client OAuth va creato di tipo **iOS**, anche se l'app è Android. È l'unico tipo di client Google che accetta il ritorno nell'app con uno schema personalizzato (`com.googleusercontent.apps.…`) senza un client secret. Il tipo "Android", invece, richiede le librerie di Google Play Services.

1. Vai su <https://console.cloud.google.com/> e crea un progetto, per esempio "MioRicettario".
2. Apri **API e servizi → Libreria**, cerca **Google Drive API** e premi **Abilita**.
3. Apri **API e servizi → Schermata consenso OAuth** (o **Google Auth Platform**):
   - Tipo utente: **Esterno**. Nome app: MioRicettario. Inserisci la tua email.
   - Ambiti (*Data access*): aggiungi `.../auth/drive.file`, `openid` ed `email`.
   - In **Pubblico** (*Audience*) premi **Pubblica app** (stato "In produzione"). È importante: in modalità "Test" Google fa scadere l'accesso ogni 7 giorni. `drive.file` non è un ambito sensibile, quindi non serve la verifica di Google.
4. Apri **Credenziali → Crea credenziali → ID client OAuth**:
   - Tipo di applicazione: **iOS**
   - ID pacchetto (*Bundle ID*): `com.gennaro.mioricettario`
5. Copia l'ID client, per esempio `123456789-abcdef.apps.googleusercontent.com`.
6. Nell'app vai in **Impostazioni → Sincronizzazione Google Drive**, incolla l'ID nel campo **Client ID Google**, tocca **Salva** e poi **Accedi con Google**. Non serve ricompilare.
7. Se dopo l'accesso Google non torna nell'app, usa il metodo alternativo: in `src/MioRicettario/GoogleOAuthConfig.cs` sostituisci `inserisci-qui-il-tuo-client-id` con la parte prima di `.apps.googleusercontent.com` (cioè `123456789-abcdef`) e ricompila.

Gli stessi passaggi, con i link diretti alle pagine di Google Cloud, si trovano anche dentro l'app: **Impostazioni → 📖 Guida**.

**Come funziona la sincronizzazione**

- Ogni ricetta diventa un file `{id}.json` nella cartella `MioRicettario` del tuo Drive.
- Se una ricetta è stata modificata su due dispositivi, vince la modifica più recente.
- Le ricette eliminate restano come "lapide" (`isDeleted: true`), così l'eliminazione arriva anche agli altri dispositivi.
- Se attivi la sincronizzazione automatica, parte all'apertura dell'app e pochi secondi dopo ogni modifica. Puoi anche avviarla a mano trascinando verso il basso la lista delle ricette.
- Con lo scope `drive.file` l'app vede solo i file che ha creato lei, non il resto del tuo Drive.

**Usarlo in due, per esempio con tua moglie.** Il modo più semplice è collegare la stessa app allo stesso account Google su entrambi i telefoni. Con account diversi, lo scope `drive.file` non permette all'app di vedere i file creati dall'altro account, anche se la cartella è condivisa. Per farlo servirebbe lo scope completo `drive`, che però richiede la verifica di Google.

## AI facoltativa (nessun abbonamento)

Vai in **Impostazioni → Lettura ricette con l'AI** e scegli:

- **Google Gemini**: ha un livello gratuito. Crei la chiave su <https://aistudio.google.com/apikey>.
- **Anthropic Claude**: credito prepagato, pagato a consumo. Crei la chiave su <https://console.anthropic.com/>.
- **OpenAI**: credito prepagato, pagato a consumo. Crei la chiave su <https://platform.openai.com/api-keys>.

Per usare **Claude**:

- Servizio: *Anthropic Claude*
- Chiave API: la chiave creata su console.anthropic.com in **API Keys**, che inizia con `sk-ant-`. Prima devi caricare un credito prepagato in **Billing**.
- Modello: lascia il campo vuoto per usare `claude-haiku-5-5`, il più economico. Per una lettura più accurata puoi scrivere `claude-sonnet-5-5`.

Puoi decidere quando usarla: *mai*, *solo se le regole non bastano* (consigliato) oppure *sempre*. La chiave resta nel portachiavi sicuro di Android (SecureStorage). Se il provider ritira il modello predefinito, puoi scriverne un altro nel campo "modello". Il pulsante **Prova** verifica chiave e modello.

## Instagram

Instagram non offre un'API pubblica per leggere le didascalie, quindi l'app le legge come farebbe il browser del telefono:

1. Prima prova la pagina di *embed* del post, che spesso si vede anche senza login.
2. Se non basta, apre la pagina del post con la tua sessione Instagram. Per averla, accedi una volta da **Impostazioni → Instagram → Accedi**. La sessione resta solo dentro l'app.
3. Se anche così non funziona (Instagram cambia spesso le sue pagine), apri il post, tieni premuta la didascalia, copiala e incollala nel riquadro **Mostra/modifica il testo della ricetta**.

Il video del post viene mostrato con l'embed ufficiale di Instagram.

## Preparazioni multiple

Ingredienti e passaggi si dividono in preparazioni con un titolo che finisce con i due punti:

```
Per la frolla:
250 g farina
100 g zucchero
Per la crema:
500 ml latte
4 tuorli
```

Mettendo lo stesso titolo anche nel procedimento ("Per la frolla:", "Crema:"…), l'app abbina ingredienti e passaggi della stessa preparazione. Va bene anche un titolo scritto in modo leggermente diverso: "Per la crema" e "Crema" vengono riconosciuti come la stessa preparazione.

- **Dettaglio ricetta**: ingredienti e passaggi sono rientrati sotto il titolo della loro preparazione. I passaggi ricominciano da 1 in ogni preparazione. La scheda **Per parti** mostra ogni preparazione come una piccola ricetta.
- **Importazione**: i titoli vengono riconosciuti dalle didascalie Instagram ("PER LA FROLLA", "Per la crema:"), dai gruppi di ingredienti di Giallo Zafferano (es. la Pastiera ha frolla, crema di grano, ripieno e guarnizione) e dalle sezioni dei blog.
- **Modifica**: il pulsante **+ Aggiungi preparazione** aggiunge il titolo sia negli ingredienti sia nel procedimento.
- **Modalità cucina**: sopra ogni passaggio compare il nome della preparazione a cui appartiene.

## Foto

- **Foto principale**: dal dettaglio tocca la foto oppure apri il menu ⋮ e scegli **Foto della ricetta**. Puoi anche usare **📷** nella pagina di modifica. La foto si prende dalla galleria o si scatta al momento.
- **Foto dei passaggi**: tocca **📷** accanto al passaggio. La foto compare sotto il testo, anche nella vista "Per parti" e nel PDF.
- Le foto vengono ridimensionate (1280 px la principale, 1024 px quelle dei passaggi), compresse e salvate dentro la ricetta. Così passano anche nella sincronizzazione, nei backup e nei file condivisi.

## Condividere e stampare una ricetta

Dal dettaglio della ricetta tocca **⤴ Condividi** e scegli:

- **Come testo**: per WhatsApp o email, con le dosi calcolate sulle porzioni che hai impostato.
- **Come PDF**: un A4 impaginato con la foto, gli ingredienti divisi per preparazione e i passaggi numerati.
- **Stampa o salva PDF**: apre la finestra di stampa di Android, con le stampanti di rete e l'opzione "Salva come PDF".
- **File per MioRicettario**: un file `.json`. Chi lo riceve, per esempio su WhatsApp, lo tocca e la ricetta viene aggiunta al suo ricettario.

## Ricettario condiviso (tu e tua moglie, ognuno con il suo account)

Con lo scope `drive.file` l'app vede solo i file creati dall'account con cui è collegata. Per lavorare in due sulla stessa cartella serve quindi l'accesso completo a Drive.

**Configurazione su Google Cloud (una volta sola):**

1. Nella schermata di consenso OAuth, in **Ambiti** (*Data access*), aggiungi anche `https://www.googleapis.com/auth/drive`.
2. Lascia l'app "In produzione". Google non verifica le app personali con questo ambito, quindi al login compare l'avviso **"Google non ha verificato questa app"**. Tocca **Avanzate → Vai a MioRicettario**. Il limite è di 100 utenti, più che sufficiente.

**Sul tuo telefono:**

1. Vai in **Impostazioni → Ricettario condiviso** e attivalo.
2. Tocca **Accedi di nuovo a Google**.
3. In **Invita** scrivi il Gmail di tua moglie e tocca **Invita come Editor**. Google le manda un'email.

**Sul telefono di tua moglie:**

1. Installa l'app, attiva **Ricettario condiviso** e tocca **Accedi con Google** con il suo account.
2. L'app trova da sola la cartella condivisa. Se non la trova, incolla il link che le hai mandato con **Condividi link** e tocca **Usa questa cartella**.

Da quel momento potete aggiungere e modificare ricette entrambi. Ogni ricetta mostra chi l'ha aggiunta. Se modificate la stessa ricetta nello stesso momento, resta la modifica più recente.

## Doppioni e ricette da rivedere

In **Impostazioni → Controllo ricettario** ci sono due schede.

**Doppioni.** L'app raggruppa le ricette con lo stesso link di origine, oppure con titolo e ingredienti simili.

- Per ogni gruppo scegli quale ricetta tenere; quella suggerita è la più completa.
- **Unisci** tiene la ricetta scelta, le aggiunge i dati che le mancano presi dalle altre (video, foto, note, etichette, preferito) ed elimina le altre.
- Se il gruppo non contiene veri doppioni, tocca **Non sono doppioni**.

**Da rivedere.** Elenca le ricette senza portata o tipologia, quelle con le preparazioni non separate e quelle con i numeri dentro i passaggi.

- **Sistema** corregge la struttura senza connessione.
- **Rileggi dalla fonte** scarica di nuovo la ricetta e ne sostituisce ingredienti e procedimento, mantenendo preferiti, note e categorie scelte.

Per una ricetta singola usa il menu ⋮ del dettaglio, alla voce **Rileggi dalla fonte**. Puoi anche rielaborare con l'AI il testo originale salvato.

All'importazione, se la ricetta c'è già, l'app chiede se aggiornare quella esistente, aprirla o salvarne una nuova.

## Portate, tipologie ed etichette

| Tipo | Valori predefiniti |
|---|---|
| Portata | Antipasti, Primi, Secondi, Contorni, Piatti unici, Pizze e lievitati, Pane, Dolci, Salse e condimenti, Bevande, Colazione |
| Tipologia | Carne, Pesce, Terra e mare, Vegetariano, Vegano |
| Etichette | Fit, Veloce, Economica, Per bambini, Senza glutine, Senza lattosio, Natale, Capodanno, Carnevale, San Valentino, Pasqua, Halloween, Estate, Inverno, Friggitrice ad aria, Bimby, Pranzo al sacco |

Le classificazioni si cambiano in tre punti:

- **Per tutto il ricettario**: in **Impostazioni → Categorie ed etichette** puoi aggiungere, rinominare, eliminare o riordinare le voci. Rinominando una voce si aggiornano anche le ricette che la usano; dando a una voce il nome di un'altra già esistente, le due vengono unite.
- **Per una ricetta**: tocca ✎, oppure la riga della classificazione nel dettaglio. Con **+** puoi creare al volo una portata, una tipologia o un'etichetta nuova.
- **Per più ricette insieme**: nella lista tocca ☑ **Seleziona**, scegli le ricette e poi **Azioni…**. Puoi impostare portata o tipologia, aggiungere o togliere un'etichetta, oppure eliminarle.

All'importazione l'app classifica le ricette da sola:

- **Portata**: dalla categoria del sito o dal titolo.
- **Tipologia**: dagli ingredienti. Se trova carne è "Carne", se trova pesce è "Pesce", se trova entrambi è "Terra e mare". Se ci sono uova, latticini o miele è "Vegetariano", altrimenti "Vegano".
- **Etichette**: da parole chiave come panettone o struffoli per Natale, colomba o pastiera per Pasqua, chiacchiere per Carnevale, "proteico" o "light" per Fit.

Se hai attivato l'AI, è lei a scegliere tra questi stessi valori. Il pulsante **Classifica le ricette già salvate** completa le ricette che non hanno ancora portata o tipologia, senza cambiare quelle già scelte. La logica è in `Core/Models/Taxonomy.cs`.

## Importare le ricette da una chat WhatsApp

1. In WhatsApp apri la chat e tocca **⋮ → Altro → Esporta chat → Senza media**.
2. Nel menu che si apre scegli **MioRicettario**, alla voce "Salva nel ricettario" o "Importa nel ricettario". In alternativa salva il file e aprilo da **+ → Importa da una chat WhatsApp**.
3. L'app mostra i link (Instagram, Giallo Zafferano, YouTube, siti di ricette) e le ricette scritte per intero nei messaggi. Le ricette che hai già salvato sono deselezionate.
4. Tocca **Importa selezionate**. Le ricette vengono salvate una alla volta, e per ciascuna l'app indica se è completa o se va completata a mano.

Prima di importare molti post Instagram conviene accedere a Instagram da **Impostazioni**.

## Facebook

I link di Facebook (post, video, reel, `fb.watch`, link brevi `facebook.com/share/…`) si importano come quelli di Instagram:

- l'app apre il post nel browser interno e ne legge il testo;
- per i video e i reel mostra il player ufficiale di Facebook.

Per i post visibili solo agli iscritti a un gruppo o agli amici, accedi prima a Facebook da **Impostazioni → Instagram e Facebook**.

**Se l'accesso non riesce:**

- Usa email o telefono e password. Non usare **"Accedi con Facebook"** dentro la pagina di Instagram: Facebook lo blocca nei browser interni delle app, ed è l'errore 400.
- Puoi sempre copiare il testo del post e incollarlo nella pagina di importazione.

## Giallo Zafferano

Gli ingredienti, i passaggi, le porzioni e i tempi si leggono dai dati strutturati della pagina. L'app toglie dai passaggi i numeri delle foto ("…a fette 1 e poi…"). Il video della ricetta (formato HLS) viene riprodotto nel player integrato. Funzionano anche le ricette dei blog `blog.giallozafferano.it`.

## Note

- Il database locale è SQLite (`ricettario.db3` nella cartella dati dell'app).
- I test in `tests/` coprono parser, scaler, sincronizzazione e importazione da Giallo Zafferano. I dati di prova in `TestData/` sono estratti ridotti delle pagine reali.
- Icona e colori: rosso pomodoro `#C8452E` e giallo zafferano `#F2A900`.

## Aggiornamenti automatici

All'avvio l'app legge `https://gennaro-russo.github.io/MioRicettario/update/latest.json`. Se il numero di build è più alto di quello installato, propone di scaricare e installare il nuovo APK (la prima volta Android chiede di consentire l'installazione da MioRicettario). In Impostazioni → Aggiornamenti c'è anche «Controlla aggiornamenti».

Per pubblicare una versione:

1. Aumenta `ApplicationDisplayVersion` e `ApplicationVersion` in `src/MioRicettario/MioRicettario.csproj`.
2. Compila l'APK in Release.
3. `scripts/pubblica-aggiornamento.sh percorso/app.apk "Novità"` (copia l'APK in `docs/update` e scrive `latest.json`).
4. `git add -f docs/update && git commit -m "Versione x.y" && git push`.

**Firma:** tutti gli APK devono avere la stessa firma, altrimenti Android rifiuta l'aggiornamento. La chiave è in `firma\MioRicettario.keystore` (fuori dal repository, conservane una copia di scorta). Se il file c'è, il progetto la usa da solo per firmare le build Release.

## Ricettario di famiglia con codice di invito

Chi invita scrive il Gmail dell'altra persona e tocca **Crea invito e codice**: l'app condivide la cartella Drive con quell'indirizzo, salva nella cartella `impostazioni-condivise.json` (servizio AI, chiave e modello di chi invita) e un file `invito-….json` cifrato con il codice (AES-GCM, chiave derivata dal codice con PBKDF2). Il codice (es. `K7PQ-4M9X`, valido 14 giorni) si manda su un altro canale insieme al link dell'APK e al Client ID Google. Chi è invitato tocca **Ho un codice di invito**, incolla il messaggio e accede a Google: l'app trova l'invito tra le cartelle condivise con lui, passa a quella cartella, applica l'AI condivisa e cancella il file d'invito.

## Lista della spesa

`Core/Shopping`: `ShoppingListBuilder` trasforma le righe degli ingredienti in voci (nome, quantità, reparto) e somma quelle uguali; `VoiceShoppingParser` interpreta le frasi dettate; `ShoppingListSync` unisce le liste dei due telefoni voce per voce (file `lista-spesa.json` nella cartella Drive). La dettatura usa il riconoscimento vocale di Android (`RecognizerIntent`, italiano).
