<p align="center">
  <img src="assets/logo.png" alt="Logo Lynk" width="120">
</p>

# Lynk

Hrajte hry z počítače doma na Android TV, telefonu nebo tabletu. Vyberete hru z gauče, Lynk ji na počítači spustí a obraz vám pošle. Bez účtu a bez cloudu, všechno zůstává v domácí síti.

[English](README.md) | [Ke stažení](https://github.com/Norryx/Lynk/releases/latest)

## Co potřebujete

- Počítač s 64bitovými Windows 10 (verze 2004) nebo novějšími a grafikou NVIDIA, AMD nebo Intel
- Android TV / Google TV, telefon nebo tablet s Androidem 7 nebo novějším
- Obojí ve stejné domácí síti, nejlépe kabelem nebo přes 5GHz Wi-Fi
- Herní ovladač. Telefon a tablet mají i tlačítka na displeji.

## Ke stažení

Z [posledního vydání](https://github.com/Norryx/Lynk/releases/latest):

| Soubor | K čemu je |
| --- | --- |
| `Lynk-x.y.z-win-x64.msi` | **Instalace pro Windows. Začněte tady,** obsahuje i obě aplikace pro Android. |
| `Lynk-x.y.z-win-x64.zip` | Windows bez instalace: rozbalte a spusťte `Lynk.exe` |
| `Lynk-x.y.z-tv.apk` | Android TV a Google TV, pro ruční instalaci |
| `Lynk-x.y.z-phone.apk` | Telefony a tablety s Androidem, pro ruční instalaci |
| `Lynk-x.y.z-source.zip` | Zdrojový kód |
| `SHA256SUMS.txt` | Kontrolní součty souborů |

## Instalace

### 1. Na počítači

1. Spusťte `.msi`. Zatím není digitálně podepsané, takže Windows může varovat: zvolte **Další informace** a **Přesto spustit**.
2. Otevřete **Lynk** z nabídky Start.
3. Otevře se **Průvodce**. Projděte jeho tři kroky: zapnutí přenosu obrazu, připojení zařízení a poslední volby. Windows se dvakrát zeptá na oprávnění správce.

Pokud používáte `.zip` a zeptá se Brána firewall, povolte Lynk v **privátních sítích**.

### 2. Na televizi, telefonu nebo tabletu

**Z počítače (nejjednodušší):** v Lynku otevřete **Zařízení**, zvolte **Přidat zařízení** a postupujte podle kroků. Na zařízení zapnete bezdrátové ladění, opíšete adresu a kód a Lynk nainstaluje správnou aplikaci. Ladění pak zase vypněte.

**Ručně:** stáhněte si do zařízení správné APK, otevřete ho a povolte instalaci z tohoto zdroje.

### 3. Spárování a hraní

1. Otevřete Lynk na zařízení a vyberte svůj počítač.
2. Porovnejte kód na obou obrazovkách a na počítači ho potvrďte, jen když je stejný.
3. Vyberte hru. Pokud některá chybí, přidejte ji na počítači v **Knihovně her**. Spustit jde i **Steam Big Picture** a **Plochu Windows**, kde ovladač hýbe myší levou páčkou nebo touchpadem.

Streamovat jde vždy jen na jedno zařízení.

## Tipy

- **Obraz se trhá:** v **Kvalitě obrazu** začněte na 1080p, 60 FPS a 20 Mb/s a zvyšujte vždy jen jednu věc.
- **Černé pruhy na telefonu:** na počítači v **Zařízení** zvolte u telefonu **Povolit tuto velikost** a potom v **Kvalitě obrazu** vyberte vlastní velikost telefonu.
- **Počítač se nenašel:** zkontrolujte, že jsou obě zařízení ve stejné síti, že ji má Windows nastavenou jako **privátní** a že místní zařízení neblokuje VPN. Adresu počítače jde zadat i ručně.
- **Probouzení počítače:** zapněte **Spouštět Lynk při startu Windows** a podle potřeby Wake-on-LAN v BIOSu.
- **Aktualizace:** nainstalujte nové `.msi` přes staré a zařízení aktualizujte přes **Přidat zařízení**.

Lynk je v rané verzi a vyzkoušený jen na několika zařízeních. Když [hlásíte problém](https://github.com/Norryx/Lynk/issues), napište i model zařízení. Pomůže také **Exportovat diagnostiku** v aplikaci na počítači, soubor si ale před sdílením projděte.

## Soukromí a bezpečnost

Počítač přijímá spojení jen z domácí sítě a ovládat ho mohou jen spárovaná zařízení. Porty Lynku neotvírejte do internetu.

## Licence

Lynk je pod licencí [GPL-3.0](LICENSE). Použité projekty a informace pro vývojáře jsou v [anglickém README](README.md#license-and-credits).
