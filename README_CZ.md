# 🚀 DevRelay AI – Návod k instalaci a použití

DevRelay AI propojí chatovací aplikaci **RelayClient** s programem **HomeServer**, který předává dotazy službě Claude Code nebo ChatGPT Codex. Když v chatu stisknete **Send**, klient uloží dotaz do složky `Data\in`. Server jej zpracuje a uloží odpověď do `Data\out`. Obě části můžete nejdřív vyzkoušet na jednom PC a pak klienta přesunout na druhý počítač.

Na [stránce projektu na GitHubu](https://github.com/1Davecz1/codex-relay) zvolte **Code → Download ZIP**. Archiv rozbalte tak, aby například v `X:\RelayClient` ležely vedle sebe složky `RelayClient`, `HomeServer` a `Data`. Příkazy níže jsou určené pro PowerShell.

## 📋 Požadavky na systém

| Kde | Co potřebujete |
|---|---|
| **Serverový počítač** | Windows, [Node.js](https://nodejs.org/) verze 18 nebo novější s nástrojem npm, připojení k internetu a účet s přístupem k vybrané AI službě. Pro oba režimy nainstalujte oba nástroje příkazového řádku (CLI). |
| **Klientský počítač** | Windows 10 nebo 11 (x64). Pro spuštění hotové aplikace stačí **.NET 8 Desktop Runtime x64**. Pokud jste stáhli zdrojový kód z GitHubu, potřebujete k prvnímu sestavení **.NET 8 SDK x64**. [Stažení .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) |
| **Oba počítače** | Přístup ke stejné složce `Data` s oprávněním číst, vytvářet, přejmenovávat a mazat soubory. Přístup ke složce dejte jen lidem, kteří mají relé používat. |

**Na jednom PC** můžete ponechat výchozí složku `X:\Data`. **Na dvou PC** musí obě cesty ukazovat na stejná data. Server může například používat místní `X:\Data` a klient tutéž složku vidět po síti jako `X:\Data`. Dvě samostatně rozbalené kopie projektu se samy nepropojí.

## 🛠️ Krok 1: Jednorázové přihlášení k AI účtům (serverový PC)

Otevřete PowerShell na serveru pod stejným účtem Windows, pod kterým později poběží HomeServer. Ověřte instalaci Node.js a nainstalujte požadované nástroje:

```powershell
node --version
npm install -g @anthropic-ai/claude-code
npm install -g @openai/codex
```

1. **Claude Code:** Spusťte `claude`. Pokud vás nástroj rovnou nevyzve k přihlášení, zadejte v jeho rozhraní `/login` a dokončete přihlášení v prohlížeči. Poté se vraťte do PowerShellu.
2. **ChatGPT Codex:** Spusťte `codex --version` pro kontrolu instalace a potom `codex login` pro přihlášení. Příkazem `codex login status` ověřte, že je účet přihlášený. Samotné číslo verze přihlášení nepotvrzuje.

Na klientském PC tato přihlášení nepotřebujete. Podrobnosti k nástrojům najdete v [dokumentaci Claude Code](https://code.claude.com/docs/en/setup) a v [návodu k instalaci Codex CLI](https://github.com/openai/codex#installation).

## 🖥️ Krok 2: Spuštění HomeServeru (serverový PC)

1. Otevřete `HomeServer\config.json`. Výchozí hodnota `"dataDir": "../Data"` znamená složku `Data` vedle `HomeServer`. Pokud bude **server** používat síťový disk, můžete hodnotu změnit například na `"dataDir": "X:/Data"`. Ostatní položky ponechte.
2. Dvakrát klikněte na `HomeServer\start.bat`. Totéž můžete provést z PowerShellu:

   ```powershell
   cd X:\RelayClient\HomeServer
   node server.js
   ```

   Tato verze serveru používá vestavěné moduly Node.js, takže ve složce `HomeServer` nemusíte spouštět `npm install`. Pokud vaše verze uvádí závislosti v `package.json`, spusťte `npm install` před prvním startem.
3. V konzoli zkontrolujte vypsanou cestu ke složce `Data` a nalezené nástroje. Server teď sleduje `Data\in`. **Nechte okno otevřené**, dokud chcete chat používat. Pro jednu sdílenou složku spusťte jen jeden HomeServer.

## 💻 Krok 3: Spuštění RelayClientu (klientský PC)

**Máte ZIP se zdrojovým kódem z GitHubu?** Složka `bin` se do repozitáře neukládá. S nainstalovaným .NET 8 SDK spusťte:

```powershell
cd X:\RelayClient
dotnet publish .\RelayClient\RelayClient.csproj -c Release -r win-x64 --self-contained false -o .\RelayClient\bin
```

**Máte hotový balíček?** Sestavení přeskočte. Při přenosu na jiný počítač zkopírujte celou složku `RelayClient\bin` včetně knihoven a zachovejte strukturu projektu.

1. Pokud klient používá výchozí místní složku, můžete ho rovnou spustit. Pro síťový disk upravte soubor **`RelayClient\bin\settings.json`** vedle aplikace:

   ```json
   {
     "DataDir": "X:\\Data"
   }
   ```

2. Spusťte **`RelayClient\bin\RelayClient.exe`**. Po změně cesty už běžící aplikaci úplně ukončete a spusťte znovu.
3. V **levém postranním panelu** vyhledejte zelenou tečku **Watcher Online**. V horní liště zvolte přihlášenou službu, napište třeba „Odpověz jedním slovem: funguje“ a stiskněte **Enter** nebo **Send**. Zelená tečka potvrzuje spojení se serverem; až odpověď v chatu ověří i přihlášení k AI.

## ✨ Hlavní funkce a klávesové zkratky

| Funkce | Jak ji použít |
|---|---|
| **Claude Code / ChatGPT Codex** | Službu můžete přepnout v horní liště i uprostřed konverzace. Další dotaz bude obsahovat dosavadní kontext. **New Chat** začne novou konverzaci. |
| **Enter / Shift+Enter** | Enter odešle zprávu, Shift+Enter vloží nový řádek. |
| **Alt+S – výběr textu z obrazovky (OCR)** | Myší označte oblast přednášky, PDF nebo obrázku. Rozpoznaný text se vloží do rozepsaného dotazu. Před odesláním zkontrolujte zejména čísla a kód. |
| **Ctrl+Shift+H – režim soustředění** | Přepne chat do jednoduchého editoru C# vzhledem připomínajícího Visual Studio. Stejná zkratka vás vrátí do chatu. |
| **Window Privacy Protection** | Ochrana hlavního okna je při spuštění zapnutá. Při podporovaném sdílení či nahrávání může být okno vynecháno nebo se zobrazí jako černá plocha; vy ho dál vidíte. Chcete-li chat ukázat například při prezentaci, zrušte zaškrtnutí v záhlaví. |
| **Auto-Clipboard Monitor** | Po zapnutí stačí v jiné aplikaci zkopírovat text pomocí **Ctrl+C**. První kopie vyplní prázdné vstupní pole; pokud už máte rozepsaný dotaz, text počká ve frontě. Odeslání potvrdíte tlačítkem **Send**. |
| **Inject to X:\** | U bloku kódu vyberte cílovou složku a název souboru. Při přepisu existujícího souboru se zobrazí porovnání změn: červeně odebrané řádky, zeleně přidané. Zápis potvrďte až po kontrole. |

## ⚠️ Řešení problémů

| Co vidíte | Co zkontrolovat |
|---|---|
| **Žlutá tečka (Drive Only)** | Klient vidí složku, ale chybí čerstvá zpráva od serveru. Spusťte `HomeServer\start.bat` a porovnejte cestu vypsanou v konzoli s nastavením klienta. Po spuštění pár sekund počkejte. |
| **Červená tečka (Offline)** | Otevřete `X:\Data` v Průzkumníku pod stejným účtem jako RelayClient. Ověřte připojení síťového disku a oprávnění k zápisu. Pokud klient oznámí přechod na místní složku, obnovte síťové připojení a klienta restartujte. |
| **Server a klient používají jinou cestu, než čekáte** | Proměnná prostředí `DATA_DIR` má přednost před nastavením v JSON. V PowerShellu vypište její hodnotu příkazem `$env:DATA_DIR` na každém PC. |
| **Hlášení o přihlášení (Not logged in)** | Na serveru spusťte pro Claude `claude` a poté `/login`, pro Codex `codex login`. Přihlaste se pod účtem, který spouští HomeServer, a odešlete dotaz znovu. Hlášení o vyčerpaném limitu řešte kontrolou limitu dané služby. |
| **Příkaz v PowerShellu funguje, ale HomeServer hlásí NOT FOUND** | Server ve Windows hledá spustitelné soubory `claude.exe` a `codex.exe`. Instalace přes npm může do cesty přidat jen spouštěč `.cmd`. Vyhledejte odpovídající `.exe` nebo použijte nativní instalaci. V `HomeServer\config.json` zadejte jeho úplnou cestu do `claudePath` nebo `codexPath` a restartujte server. |
| **Chybí RelayClient.exe nebo aplikace při spuštění žádá .NET** | Pokud jste stáhli zdrojový ZIP, proveďte `dotnet publish` podle kroku 3. Pokud už máte hotový balíček, doinstalujte **.NET 8 Desktop Runtime x64** a ponechte knihovny vedle `RelayClient.exe`. |
