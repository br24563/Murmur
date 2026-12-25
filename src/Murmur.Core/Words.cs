// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Murmur.Core;

/// <summary>
/// Button names that ask first, in the languages Windows apps often show. Apps use the language of Windows, not of the owner's voice.
/// Matching ignores case and accents. An entry ending in * matches the start of a word. A wrong word here only costs one extra question;
/// a missing one lets a click through, so when in doubt a word goes in. English lives in <see cref="Safety"/>.
/// </summary>
internal static class Words
{
    public static string Fold(string s)
    {
        var b = new StringBuilder();
        // Normalize throws on half a character. Runes put a sign in its place.
        foreach (var c in string.Concat(s.EnumerateRunes()).Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('’', '\'');
    }

    private static Regex Pattern(string[] entries, string start = "") => new(start + @"(?<!\w)(?:" + string.Join("|", entries.Select(e =>
    {
        var stem = e.EndsWith('*');
        return Regex.Escape(Fold(stem ? e[..^1] : e)).Replace(@"\ ", @"\s+") + (stem ? @"\w*" : "");
    })) + @")(?!\w)", RegexOptions.CultureInvariant);

    public static bool Risky(string label) => RiskyRx.IsMatch(Fold(label));
    public static bool Runs(string label) => RunsRx.IsMatch(Fold(label));
    public static bool Sends(string label) => SendsRx.IsMatch(Fold(label));

    // The whole name counts for these, so "Continue reading" is not "Continue". A name is given as Plain makes it.
    /// <summary>An answer that carries something out, such as OK or Yes. What it does is written somewhere else in the window.</summary>
    public static bool Answers(string plain) => AnswersRx.IsMatch(Fold(plain));
    /// <summary>Next, Save, Close and the like: everyday buttons that are answers only in a dialog or form.</summary>
    public static bool MayAnswer(string plain) => MayAnswerRx.IsMatch(Fold(plain));
    public static bool Cancels(string plain) => CancelsRx.IsMatch(Fold(plain));
    public static bool Steps(string plain) => StepsRx.IsMatch(Fold(plain));
    /// <summary>Window buttons that only change the size.</summary>
    public static bool Sizes(string plain) => SizesRx.IsMatch(Fold(plain));
    /// <summary>A field for a password or a card's code, by its name: pages can hide that it is one.</summary>
    public static bool Secret(string plain) => SecretRx.IsMatch(Fold(plain));
    public static bool To(string plain) => ToRx.IsMatch(Fold(plain));
    public static bool Copies(string plain) => CopiesRx.IsMatch(Fold(plain));

    /// <summary>
    /// A name as a person reads it: no invisible characters, full-width and circled letters as plain ones, letters that only look Latin
    /// as Latin, SendNow and send_now as two words.
    /// </summary>
    public static string Plain(string s)
    {
        var b = new StringBuilder();
        foreach (var r in s.EnumerateRunes()) if (Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.Control)) b.Append(r.ToString());
        s = b.ToString().Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD);
        b.Clear();
        foreach (var c in s) if (CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)) b.Append(Twins.IndexOf(c) is >= 0 and var i ? Latin[i] : c);
        s = Regex.Replace(b.ToString().Normalize(NormalizationForm.FormC), "(?i)sharepoint", "sharepoint", RegexOptions.CultureInvariant);
        return Regex.Replace(s, @"(?<=\p{Ll})(?=\p{Lu})|(?<=\p{L})(?=\d)|(?<=\d)(?=\p{L})|_", " ", RegexOptions.CultureInvariant);
    }

    /// <summary>Cyrillic and Greek letters that look Latin, and their twins in the same place.</summary>
    private const string Twins = "АВЕЅІЈКМНОРСТУХаеѕіјорсухԁԛԝһΑΒΕΖΗΙΚΜΝΟΡΤΥΧανορυ", Latin = "ABESIJKMHOPCTYXaesijopcyxdqwhABEZHIKMNOPTYXavopu";

    private static readonly string[] RiskyWords =
    [
        // Czech
        "odesl*", "poslat", "pošli", "pošlete", "přeposl*", "přepošl*", "odpovědět všem", "smaz*", "smaž*", "vymaz*", "vymaž*",
        "odstran*", "odstraň*", "koš", "koše", "koši", "zahod*", "neukládat", "neukládej*", "zaplat*", "platb*", "koupit", "kup", "kupte",
        "nakoup*", "objedn*", "pokladn*", "předplat*", "zrušit odběr", "převést", "převeď*", "převod*", "darov*", "publik*",
        "zveřejn*", "sdílet", "sdílej*", "pozvat", "pozvi*", "potvrd*", "potvrď*", "schval*", "schvál*", "přijmout", "přijímám",
        "souhlas*", "autoriz*", "povol*", "udělit", "nainstal*", "instalovat", "odinstal*", "resetovat", "obnovit nastavení",
        "formátovat", "naformát*", "odhlás*", "odebrat", "odeber*", "zaplac*", "vypnout", "restartovat", "sloučit", "přepsat", "nahradit", "nahraď*",
        "uhrad*", "vysypat", "spustit", "spusť*", "ukončit úlohu", "zrušit předplatné",
        // Slovak
        "vysypať", "spustiť", "zahodiť", "neukladať", "potvrdiť", "schváliť", "povoliť", "odstrániť", "prihlásiť na odber",
        "odosl*", "odošl*", "zmaz*", "zmaž*", "kôš", "koša", "zaplať*", "kúpiť", "kúp", "kúpte", "predplat*", "previesť", "prevod*",
        "zdieľ*", "pozvať", "súhlas*", "prijať", "odinštal*", "nainštal*", "odhlás*", "vypnúť", "reštartovať", "zlúčiť", "prepísať",
        // German
        "senden", "sende", "absenden", "abschicken", "schicken", "versend*", "allen antworten", "weiterleiten", "lösch*", "entfern*",
        "papierkorb", "verwerf*", "nicht speichern", "bezahl*", "zahlen", "zahlungspflichtig*", "kauf", "kaufen", "kaufe", "bestell*", "zur kasse",
        "kasse", "abonnier*", "kündig*", "überweis*", "abheben", "spenden", "einreichen", "veröffentlich*", "posten", "teilen",
        "einladen", "bestätig*", "genehmig*", "akzeptier*", "zustimm*", "autorisier*", "erlaub*", "gewähr*", "installier*",
        "deinstallier*", "zurücksetz*", "formatier*", "abmeld*", "herunterfahr*", "neu starten", "neustart*", "zusammenführ*",
        "überschreib*", "ersetz*", "ausloggen", "ausführen", "leeren", "zahlung*", "buchen", "deaktivier*", "ausschalten", "ohne speichern", "trotzdem",
        // Polish
        "wyślij", "wysłać", "wyślę", "przekaż dalej", "odpowiedz wszystkim", "usuń", "usun*", "kosz", "odrzuć", "nie zapisuj",
        "zapłać", "zapłac*", "płatnoś*", "kup", "kupić", "kupuj*", "zamów", "zamówi*", "zamówienie", "subskryb*", "przelew*",
        "przelej", "wypłać", "wypłac*", "przekaż darowiznę", "opublikuj*", "udostępnij*", "zaproś", "zapros*", "potwierdź*",
        "potwierdz*", "zatwierdź*", "zatwierdz*", "akceptuj*", "zgadzam się", "autoryzuj*", "zezwól", "zezwol*", "zainstaluj*",
        "odinstaluj*", "resetuj*", "sformatuj*", "wyloguj*", "wyłącz*", "uruchom ponownie", "scal", "scalić", "nadpisz*", "zastąp*", "prześlij", "przesłać",
        "uruchom*", "wykonaj", "opróżnij", "rezerwuj*", "zarezerwuj*", "dezaktywuj*", "bez zapisywania",
        // French
        "envoyer", "envoie", "envoyez", "répondre à tous", "transférer", "supprim*", "effac*", "corbeille", "ne pas enregistrer",
        "payer", "paie*", "paiement", "achet*", "commander", "passer la commande", "s'abonner", "se désabonner", "virement",
        "retirer", "faire un don", "soumettre", "publier", "partager", "inviter", "confirm*", "approuv*", "accepter", "j'accepte",
        "autoris*", "installer", "désinstaller", "réinitialis*", "formater", "se déconnecter", "déconnexion", "éteindre",
        "redémarrer", "fusionner", "écraser", "remplacer", "valider", "régler", "acheter",
        "exécuter", "vider", "jeter", "réserver", "désactiver", "résili*", "sans enregistrer",
        // Spanish
        "enviar", "envía", "responder a todos", "reenviar", "elimin*", "borrar", "borra", "papelera", "descartar", "no guardar",
        "pagar", "paga", "comprar", "compre", "realizar pedido", "tramitar pedido", "suscrib*", "transferir", "retirar", "donar", "publicar",
        "compartir", "invitar", "confirmar", "aprobar", "aceptar", "autorizar", "permitir", "instalar", "desinstalar",
        "restablecer", "formatear", "cerrar sesión", "apagar", "reiniciar", "fusionar", "sobrescribir", "reemplazar", "hacer pedido", "compra",
        "ejecutar", "vaciar", "mandar", "reservar", "desactivar", "pago", "sin guardar",
        // Italian
        "invia", "inviare", "rispondi a tutti", "inoltra", "elimina", "cancella", "cestino", "scarta", "non salvare", "pagare",
        "acquista", "compra", "ordina", "procedi all'ordine", "cassa", "abbonati", "trasferisci", "preleva", "dona", "pubblica",
        "condividi", "invita", "conferma", "approva", "accetta", "autorizza", "consenti", "installa", "disinstalla", "ripristina",
        "formatta", "disconnetti", "spegni", "riavvia", "unisci", "sovrascrivi", "sostituisci", "paga", "rimuovi", "esci",
        "esegui", "svuota", "invio", "prenota", "disattiva", "pagamento", "senza salvare",
        // Portuguese
        "encaminhar", "excluir", "apagar", "lixeira", "não salvar", "não guardar", "finalizar compra", "assinar", "sacar", "doar",
        "compartilhar", "partilhar", "convidar", "aceitar", "redefinir", "formatar", "terminar sessão", "desligar", "mesclar",
        "substituir", "sobrescrever", "enviar", "remover", "deletar", "pagamento", "pagar", "comprar", "sair", "assin*",
        "executar", "esvaziar", "desativar", "sem salvar", "sem guardar",
        // Dutch
        "verzenden", "verstuur", "versturen", "allen beantwoorden", "doorsturen", "verwijder*", "prullenbak", "niet bewaren",
        "betaal", "betalen", "kopen", "koop", "bestel*", "afrekenen", "abonneer*", "overmaken", "doneer*", "publiceer*", "delen",
        "uitnodigen", "bevestig*", "goedkeur*", "accepteer*", "akkoord", "toestaan", "installeer*", "herstellen", "formatteer*",
        "afmelden", "uitloggen", "uitschakelen", "herstarten", "samenvoegen", "overschrijven", "vervangen", "wissen", "opzeggen",
        "verzend*", "stuur", "uitvoeren", "legen", "leegmaken", "reserveer*", "boeken", "zonder opslaan",
    ];

    /// <summary>In apps that run code, these buttons start or paste something.</summary>
    private static readonly string[] RunsWords =
    [
        "spustit", "spusť*", "spust*", "vložit", "vlož*", "pokračovat", "pokračuj*", "přehrát", "ladit",   // Czech
        "spustiť", "vložiť", "pokračovať",                                                               // Slovak
        "ausführen", "starten", "einfügen", "fortfahren", "weiter", "abspielen",                         // German
        "uruchom*", "wykonaj", "wklej", "kontynuuj",                                                     // Polish
        "exécuter", "lancer", "coller", "continuer", "démarrer",                                         // French
        "ejecutar", "iniciar", "pegar", "continuar",                                                     // Spanish
        "esegui", "avvia", "incolla", "continua",                                                        // Italian
        "executar", "colar",                                                                             // Portuguese
        "uitvoeren", "plakken", "doorgaan",                                                              // Dutch
    ];

    /// <summary>A label that starts with one of these sends a message.</summary>
    private static readonly string[] SendWords =
    [
        "odeslat", "poslat", "odoslať", "senden", "absenden", "wyślij", "prześlij", "envoyer", "enviar", "invia", "verzenden", "versturen",
    ];

    private static readonly string[] AnswerWords =
    [
        "ok", "okay", "ok *", "yes", "yes *", "no", "continue", "continue anyway", "continue with *", "continue as *", "proceed", "proceed *", "apply", "apply changes", "apply settings", "apply now", "finish", "finalize", "complete", "i understand",
        "ano", "ano *", "ne", "pokračovat", "použít", "dokončit",                         // Czech
        "áno", "áno *", "nie", "pokračovať", "použiť", "dokončiť",                         // Slovak
        "ja", "ja *", "nein", "fortfahren", "übernehmen", "anwenden", "fertigstellen", "beenden",   // German
        "tak", "tak *", "kontynuuj", "zastosuj", "zakończ",                                // Polish
        "oui", "oui *", "non", "continuer", "appliquer", "terminer",                       // French
        "sí", "sí *", "continuar", "aplicar", "terminar", "finalizar",                     // Spanish, Portuguese
        "sì", "continua", "applica", "fine", "termina",                                    // Italian
        "sim", "sim *", "não", "concluir", "nee", "doorgaan", "toepassen", "voltooien",      // Portuguese, Dutch
    ];

    private static readonly string[] StepWords = ["next", "další", "ďalej", "dále", "weiter", "dalej", "suivant", "siguiente", "avanti", "próximo", "seguinte", "avançar", "volgende"];

    private static readonly string[] MayAnswerWords =
    [
        .. StepWords, "go", "done", "not now", "later", "maybe later", "skip", "dismiss", "save", "save *", "close", "accept", "submit", "update", "create", "add", "start", "open",
        "hotovo", "uložit", "uložit *", "uložiť", "uložiť *", "zavřít", "zavrieť", "fertig", "speichern", "schließen", "los", "gotowe", "zapisz", "zapisz *", "zamknij",
        "terminé", "enregistrer", "fermer", "listo", "hecho", "guardar", "cerrar", "fatto", "salva", "chiudi", "concluído", "salvar", "fechar", "klaar", "opslaan", "sluiten",
    ];

    private static readonly string[] CancelWords = ["cancel", "abort", "zrušit", "storno", "zrušiť", "abbrechen", "anuluj", "annuler", "cancelar", "annulla", "annuleren"];

    private static readonly string[] SizeWords =
    [
        "minimi*", "maximi*", "massimizza", "maksymalizuj", "restore", "restore *", "back", "system", "system menu", "obnovit", "obnoviť", "wiederherstellen", "verkleinern", "przywróć", "réduire", "agrandir",
        "restaurar", "ripristina", "herstellen", "riduci a icona", "zpět", "späť", "zurück", "wstecz", "précédent", "atrás", "indietro", "voltar", "terug",
    ];

    private static readonly string[] SecretWords =
    [
        "password", "passwords", "passwort", "passcode", "passphrase", "pass phrase", "pass word", "heslo", "hesla", "kennwort", "hasło", "mot de passe", "contraseña", "senha", "palavra passe", "wachtwoord",
        "parola", "recovery key", "cvv", "cvv 2", "cvc", "cvc 2", "security code", "recovery phrase", "seed phrase", "private key", "secret key", "pin code", "pin number", "enter pin", "enter your pin",
    ];

    // ---- names known to be harmless --------------------------------------------------------------------------------
    // The other way round from the lists above: what is not here asks. So a word goes in only when it does the same everywhere: it moves around,
    // shows, looks for, plays or styles something. Words that also buy, send, print, start or change something stay out, such as Open, Start,
    // Paste, Unmute, Got it. A missing word costs one question, a wrong one lets a click through.

    /// <summary>
    /// Whole names, as Name in <see cref="Safety"/> makes them: small letters, no signs. Numbers in them do not count: "Page 3", "Show 12 replies".
    /// Other languages come after the English ones.
    /// </summary>
    private static readonly string[] HarmlessNames = Names("""
        back|previous|expand|collapse|minimize|maximize|calendar|profile|home|up|up one level|up to desktop|up to documents|up to downloads|up to pictures|up to this pc|menu|main menu|start of page|page|next page|previous page|first page|last page|next slide|previous slide|next image|previous image|next photo|previous photo|next message|previous message|next result|previous result|next tab|previous tab|next chapter|previous chapter
        older|newer|scroll to top|scroll to bottom|scroll down|scroll up|scroll left|scroll right|back to top|top of page|jump to latest|skip to content|skip to main content|skip navigation|load more|load comments|load more comments|continue reading|read more|learn more|more|less|more options|more actions|more info|more information|more details|about|about us|contact us|contact|faq|faqs|help|get help|help and support|keyboard shortcuts|table of contents|contents
        search|search mail|search messages|search tabs|search settings|search the web|search with your voice|find|find next|find previous|find on page|find in page|clear search|clear filter|clear filters|clear selection|clear entry|clear formatting|filter|filters|filter by|apply filter|apply filters|sort|sort by|sort by name|sort by date|sort by size|sort by type|sort by price|sort by relevance|sort ascending|sort descending|group by|select all|select none|deselect all
        new tab|new window|new folder|new mail|new email|new message|new chat|new note|new document|blank document|new event|new slide|compose|reply|rename|attach|attach file|attach files|insert|insert link|insert picture|insert image|insert table|insert chart|insert emoji|insert symbol|add emoji|copy|copy link|copy path|copy as path|copy text|undo|undo typing|redo|redo typing|archive|like|sign in|log in|no thanks|properties|word count|word wrap|spell check|spelling
        inbox|drafts|sent items|starred|important|all mail|chats|channels|threads|mentions|activity|direct messages|emoji|emojis|stickers|conversation info|pinned messages|contacts|downloads|history|bookmarks|favorites|favourites|reading list|extensions|settings and more|view site information|side panel|sidebar|developer tools|documents|pictures|music|desktop|this pc|recent|recents
        refresh|reload|zoom|zoom in|zoom out|zoom to fit|fit to page|fit to width|actual size|full screen|fullscreen|enter full screen|exit full screen|exit fullscreen|read mode|reading view|reader view|print preview|print layout|web layout|page layout|slide sorter|slide show|normal view|grid view|list view|month view|week view|day view|year view|presenter view|focus mode|grid|list|tiles|details|content|large icons|extra large icons|medium icons|small icons|preview|preview pane|details pane|navigation pane|navigation|ruler|gridlines|outline|thumbnails|formula bar|status bar|toolbar
        bold|italic|underline|strikethrough|subscript|superscript|font|fonts|font size|font color|font colour|text color|text colour|text highlight color|highlight color|formatting options|align left|align center|align centre|align right|center|centre|justify|bullets|bulleted list|numbering|numbered list|increase indent|decrease indent|line spacing|heading|quote|code block|wrap text|merge and center|increase font size|decrease font size|layout|design|edit|view|file|format|tools|window
        pause|next track|previous track|next song|previous song|next video|previous video|shuffle|enable shuffle|disable shuffle|repeat|enable repeat|loop|mute|volume|mute speaker volume|volume up|volume down|captions|subtitles|turn on captions|turn off captions|turn on subtitles|turn off subtitles|turn off microphone|turn off camera|turn off mic|turn off the camera|turn off the microphone|theater mode|theatre mode|exit theater mode|playback speed|rewind|fast forward|skip ad|skip ads|skip intro|lyrics|queue|now playing|now playing view|library|your library|playlists|albums|artists|songs|podcasts|mini player|miniplayer|picture in picture
        directions|get directions|layers|satellite|terrain|traffic|street view|nearby|restaurants|hotels|walking|driving|transit|cycling|reverse starting point and destination|map
        today|go to today|day|week|month|year|agenda|work week|next week|previous week|next month|previous month|next year|previous year|next day|previous day|hourly|daily|weekly
        settings|options|preferences|display|sound|personalization|personalisation|accessibility|privacy|advanced|advanced settings|language|appearance|general|themes|notifications|my account|account settings|installed apps|night light settings|battery usage
        comments|reviews|description|specifications|photos|images|videos|news|sport|sports|weather|maps|categories|products|men|women|all|overview
        zero|one|two|three|four|five|six|seven|eight|nine|plus|minus|equals|equal|multiply by|multiply|divide by|divide|percent|square|square root|reciprocal|decimal separator|positive negative|backspace|all clear|left parenthesis|right parenthesis|pi|sine|cosine|tangent|scientific|standard|sin|cos|tan|log|ln|ac|ce|ans|1 x|x 2
        zpět|dopředu|hledat|vyhledat|nabídka|nastavení|nápověda|domů|zobrazit více|zobrazit méně|více|další stránka|předchozí stránka|předchozí|nová karta|nové okno|nová složka|nová zpráva|odpovědět|kopírovat|zpět zpět|znovu|tučné|kurzíva|podtržené|přiblížit|oddálit|celá obrazovka|dnes|soubor|úpravy|zobrazit|stažené soubory|historie|pozastavit|číst dál|vybrat vše
        späť|hľadať|vyhľadať|ponuka|nastavenia|pomocník|domov|zobraziť viac|zobraziť menej|viac|ďalšia strana|predchádzajúca strana|nová správa|nový priečinok|nové okno|odpovedať|kopírovať|tučné|kurzíva|podčiarknuté|priblížiť|vzdialiť|celá obrazovka|dnes|súbor|úpravy|zobraziť|pozastaviť|čítať ďalej|vybrať všetko
        zurück|vorwärts|suchen|suche|menü|einstellungen|hilfe|startseite|mehr|mehr anzeigen|weniger anzeigen|alle anzeigen|mehr erfahren|nächste seite|vorherige seite|vorherige|neuer tab|neues fenster|neuer ordner|neue nachricht|neue e mail|antworten|kopieren|rückgängig|wiederholen|fett|kursiv|unterstrichen|vergrößern|verkleinern|vollbild|heute|datei|bearbeiten|ansicht|verlauf|lesezeichen|weiter lesen|weiterlesen|alles auswählen|aktualisieren|filtern|sortieren|inhaltsverzeichnis|stummschalten
        wstecz|szukaj|wyszukaj|menu|ustawienia|pomoc|strona główna|więcej|pokaż więcej|pokaż mniej|następna strona|poprzednia strona|poprzedni|nowa karta|nowe okno|nowy folder|nowa wiadomość|odpowiedz|kopiuj|cofnij|ponów|pogrubienie|kursywa|podkreślenie|powiększ|pomniejsz|pełny ekran|dzisiaj|plik|edycja|widok|historia|wstrzymaj|czytaj dalej|zaznacz wszystko|odśwież
        retour|rechercher|menu|paramètres|aide|accueil|plus|afficher plus|afficher moins|voir plus|voir moins|tout afficher|en savoir plus|page suivante|page précédente|précédent|nouvel onglet|nouvelle fenêtre|nouveau dossier|nouveau message|répondre|copier|annuler la frappe|rétablir|gras|italique|souligné|zoom avant|zoom arrière|plein écran|aujourd'hui|fichier|modifier|affichage|historique|favoris|lire la suite|tout sélectionner|actualiser|filtrer|trier
        atrás|adelante|buscar|menú|configuración|ajustes|ayuda|inicio|más|mostrar más|mostrar menos|ver más|ver menos|ver todo|más información|página siguiente|página anterior|anterior|nueva pestaña|nueva ventana|nueva carpeta|nuevo mensaje|responder|copiar|deshacer|rehacer|negrita|cursiva|subrayado|acercar|alejar|pantalla completa|hoy|archivo|edición|editar|vista|historial|favoritos|leer más|seguir leyendo|seleccionar todo|actualizar página|filtrar|ordenar por|pausar
        indietro|avanti veloce|cerca|menù|impostazioni|guida|aiuto|home page|altro|mostra altro|mostra meno|mostra tutto|scopri di più|pagina successiva|pagina precedente|precedente|nuova scheda|nuova finestra|nuova cartella|nuovo messaggio|rispondi|copia|ripeti|grassetto|corsivo|sottolineato|ingrandisci|riduci|schermo intero|oggi|modifica|visualizza|cronologia|preferiti|leggi tutto|continua a leggere|seleziona tutto|aggiorna pagina|filtra|pausa
        voltar|avançar página|pesquisar|procurar|configurações|definições|ajuda|página inicial|início|mais|mostrar mais|ver mais|ver tudo|saiba mais|próxima página|nova guia|novo separador|nova janela|nova pasta|nova mensagem|desfazer|refazer|negrito|itálico|sublinhado|ampliar|reduzir|tela cheia|ecrã inteiro|hoje|arquivo|ficheiro|exibir|histórico|ler mais|continuar lendo|selecionar tudo
        terug|zoeken|instellingen|hulp|startpagina|meer|meer weergeven|minder weergeven|alles weergeven|meer informatie|volgende pagina|vorige pagina|vorige|nieuw tabblad|nieuw venster|nieuwe map|nieuw bericht|beantwoorden|kopiëren|ongedaan maken|opnieuw|vet|cursief|onderstrepen|inzoomen|uitzoomen|volledig scherm|vandaag|bestand|bewerken|beeld|geschiedenis|lees meer|verder lezen|alles selecteren|vernieuwen|pauzeren
        """);

    /// <summary>Harmless only as they are: with a number these can be a bet or an amount.</summary>
    private static readonly string[] HarmlessAlone = [.. Names("""
        go|done|save|save as|save all|save changes|save draft|save a copy|save file|save image|save page|save image as|save page as|save link as|close|x|play|play video|play music|b|i|u|c|e
        not now|later|maybe later|skip|dismiss
        hotovo|uložit|uložit jako|uložit změny|uložiť|uložiť ako|uložiť zmeny|zavřít|zavrieť|přehrát|prehrať|fertig|speichern|speichern unter|änderungen speichern|schließen|los|abspielen|gotowe|zapisz|zapisz jako|zapisz zmiany|zamknij|odtwórz
        terminé|enregistrer|enregistrer sous|fermer|lire|listo|hecho|guardar|guardar como|guardar cambios|cerrar|reproducir|fatto|salva|salva con nome|chiudi|riproduci|concluído|salvar|salvar como|fechar|reproduzir|klaar|opslaan|opslaan als|sluiten|afspelen
        """), .. StepWords, .. CancelWords];

    // What English names are often put together from. Only things on this list: "Show interest" and "Open door" are not about the screen.
    private const string Parts = "main menu|menu|navigation menu|navigation pane|navigation|sidebar|side bar|side panel|panel|pane|toolbar|ribbon|details|more details|details pane|preview|preview pane|more|less|all|options|more options|captions|subtitles|transcript|description|full description|lyrics|filters|legend|hidden files|hidden items|file extensions|file name extensions|weekends|week numbers|gridlines|ruler|outline|thumbnails|formula bar|status bar|layers|traffic|map|replies|comments|more replies|more comments|all comments|all replies|quoted text|original";
    private const string Places = "home|results|all results|search results|more results|messages|photos|all photos|images|videos|pictures|list|grid|calendar|gallery|inbox|folders|downloads|all downloads|history|bookmarks|favorites|favourites|settings|preferences|help|queue|library|playlists|channels|members|participants|people|contacts|profile|headings|tabs|all tabs|statistics|source|page source|notes|previous messages|older posts|newer posts|reviews|all reviews|products|all products|categories|properties|tasks|events|files|all files|folder|in folder|today|top|full size|larger image|larger map|on map|keyboard shortcuts|site information|table of contents|notifications";
    private static readonly Regex HarmlessRx = Whole([.. HarmlessNames]), HarmlessAloneRx = Whole([.. HarmlessAlone]), ShowsRx = new(
        $"^((show|hide|view|see|open|close|expand|collapse|toggle) (the )?({Parts})" + $"|(show|view|see|open|browse|go to|back to|return to|switch to|search|search in) (the |your |my )?({Places})" +
        // A list of choices opens, whatever it is about: "More options for Song", "Open account menu".
        @"|more (options|actions)( .+)?|(show|open|view|see) (?!.*\band\b)(\w+ ){1,3}(options|menu|settings|details))$", RegexOptions.CultureInvariant);

    /// <summary>A key or a kind of control that some apps put behind the name: "New tab Ctrl+T", "Reply button".</summary>
    private static readonly Regex TailRx = new(@"(?<=\w)( keyboard)?( shortcut)?( (ctrl|strg|alt|shift|win))+( (\w|f\d+|enter|tab|home|end|delete|entf|plus|minus|space|left|right|up|down))?$|(?<=\w)( keyboard)? shortcut \w$|(?<=\w) (button|icon|unread|collapsed|expanded|selected|not selected)$", RegexOptions.CultureInvariant);

    private const string Months = "january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sep|sept|oct|nov|dec|monday|tuesday|wednesday|thursday|friday|saturday|sunday|mon|tue|wed|thu|fri|sat|sun";
    /// <summary>A day in a calendar or a number of two digits. Free on its own, but also an answer to a question: how much, or when.</summary>
    private static readonly Regex CountsRx = new($@"^\d\d$|^(?=.*\b({Months})\b)(({Months}|today|\d{{1,2}}|(19|20)\d\d|st|nd|rd|th)( |$))+$", RegexOptions.CultureInvariant);

    private static string[] Names(string list) => [.. list.Split(['|', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => Regex.Replace(n, @"[^\p{L}\p{N}]+", " ", RegexOptions.CultureInvariant))];

    /// <summary>The name is known to do nothing that needs a question. Everything not known gives false, in any language.</summary>
    public static bool Harmless(string plain)
    {
        var name = Fold(plain);
        for (var tail = TailRx.Match(name); ; tail = TailRx.Match(name))
        {
            if (HarmlessAloneRx.IsMatch(name) || CountsRx.IsMatch(name)) return true;
            var words = Regex.Replace(name, @"(?<!\w)\d+(?!\w)", " ", RegexOptions.CultureInvariant);
            words = Regex.Replace(words, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
            if (HarmlessRx.IsMatch(name) || HarmlessRx.IsMatch(words) || ShowsRx.IsMatch(words)) return true;
            if (!tail.Success) return false;
            name = name[..tail.Index];
        }
    }

    /// <summary>A number or day: harmless on its own, an answer next to a Cancel, a price or a warning.</summary>
    public static bool Counts(string plain) => CountsRx.IsMatch(Fold(plain));

    // ---- links that act --------------------------------------------------------------------------------------------
    // A link mostly carries the name of a thing, so unknown ones cannot all ask. These sound like a button.

    /// <summary>First words of short English names that ask for something to be done.</summary>
    private const string OrderWords = "accept|activate|add|admit|apply|archive|arm|arrange|ask|assign|back this|back up|begin|bid|boost|borrow|build|burn|cast|certify|change|check in|check into|choose|chip in|claim|clean|close|compress|configure|convert|copy|count|create|crosspost|cut|deal|decrypt|demote|dismount|do|donate|double|download|downvote|draw|duplicate|edit|eject|enable|encrypt|endorse|engage|enter|escalate|export|extend|fax|file a|file an|file claim|file taxes|finish|fix|flag|flash|follow|forfeit|forget|fund|get|gift|give|go ahead|go all in|go for|go invisible|go online|got|hail|hand|hang up|hide|hire|hold|import|initiate|keep|kick|lease|lend|let|lock|lodge|log in|make|mark|match|mount|move|mute|new meeting|new transfer|nominate|not going|notarize|offer|open|opt|optimize|order|overclock|pair|participate|paste|pick|pin|play for|play now|preheat|present|print|promote|quarantine|raise|rate|recommend|refill|register|reject|renew|rent|repair|report|request|reschedule|resolve|restore|ring|roll|rsvp|save|schedule|secure|select|set|settle|ship|show interest|sign in with|skip|snap|spin|split|start|stop|super like|support|surrender|swap|swear|swipe|switch|sync|take|test|thumbs|tip|try|turn|unfollow|unlock|unmount|unmute|upvote|use|verify|vote|waive|wire";
    /// <summary>Words of other languages, anywhere in a short name, that ask for something to be done.</summary>
    private static readonly string[] OrdersElsewhere =
    [
        "jetzt", "teilnehm*", "mitmach*", "abstimm*", "starten", "drucken", "mieten", "ausleihen", "sichern", "melden", "anmeld*", "registrieren", "beantragen", "hinzufugen", "anfordern", "herunterladen", "beitreten", "folgen", "vereinbaren", "loslegen", "auswahlen", "andern", "behalten", "ablehnen",
        "hlasovat", "hlasovať", "vytisknout", "vytlačiť", "pronajmout", "prenajať", "začít", "začať", "přidat", "pridať", "stáhnout", "stiahnuť", "sledovat", "sledovať", "registrovat", "registrovať", "zaregistr*", "přihlásit", "prihlásiť", "zapojit", "zapojiť", "vyžádat", "vyžiadať", "změnit", "zmeniť", "odmítnout", "odmietnuť",
        "głosuj", "zagłosuj", "drukuj", "wypożycz", "wynajmij", "rozpocznij", "dodaj", "pobierz", "obserwuj", "zarejestruj", "zapisz się", "dołącz", "odrzuć", "zmień", "weź udział",
        "participer", "voter", "louer", "imprimer", "commencer", "ajouter", "télécharger", "suivre", "s'inscrire", "inscri*", "rejoindre", "demander", "refuser", "changer", "profite*", "j'en",
        "votar", "alquilar", "imprimir", "participar", "empezar", "comenzar", "añadir", "agregar", "descargar", "seguir", "registrar*", "inscrib*", "unirse", "únete", "solicitar", "rechazar", "cambiar",
        "vota", "noleggia", "stampa", "partecipa", "inizia", "aggiungi", "scarica", "segui", "registrati", "iscriviti", "unisciti", "richiedi", "rifiuta", "cambia",
        "alugar", "começar", "adicionar", "baixar", "transferir", "inscrever*", "cadastr*", "participe", "entrar em", "recusar", "mudar",
        "stemmen", "stem", "huren", "afdrukken", "beginnen", "toevoegen", "downloaden", "volgen", "aanmelden", "registreren", "deelnemen", "aanvragen", "weigeren", "wijzigen",
    ];
    private static readonly Regex OrdersRx = new($"^(please |yes |just |now |quick |one |1 )*({OrderWords})( |$)" + @"|(^| )(me|my|us|now|i|i'm|please|yes|yours)( |$)|^\w+ (it|this|all|here)$", RegexOptions.CultureInvariant), OrdersElsewhereRx = Pattern(OrdersElsewhere);

    /// <summary>A short name that sounds like a button: an order, or words such as "now", "me" and "my".</summary>
    public static bool Orders(string plain, int most) => plain.Split(' ').Length <= most && (OrdersRx.IsMatch(Fold(plain)) || OrdersElsewhereRx.IsMatch(Fold(plain)));

    private static readonly Regex AnswersRx = Whole(AnswerWords), MayAnswerRx = Whole(MayAnswerWords), CancelsRx = Whole(CancelWords), StepsRx = Whole(StepWords), SizesRx = Whole(SizeWords),
        ToRx = Whole(["to", "to *", "recipient", "recipients", "komu", "an", "do", "à", "a", "para", "aan"]), CopiesRx = Whole(["cc", "bcc", "cc *", "bcc *", "kopie", "skrytá", "cci", "cco", "ccn"]),
        SecretRx = new("^(enter |your |card )*pin$|^(?!search|find|hledat|suche)" + ".*" + Pattern(SecretWords), RegexOptions.CultureInvariant);

    /// <summary>The whole name must be one of these. An entry ending in * matches longer names too.</summary>
    private static Regex Whole(string[] entries) => new("^(?:" + string.Join("|", entries.Select(e => Regex.Escape(Fold(e.TrimEnd('*'))) + (e.EndsWith('*') ? ".*" : ""))) + ")$", RegexOptions.CultureInvariant);

    private static readonly Regex RiskyRx = Pattern(RiskyWords), RunsRx = Pattern(RunsWords), SendsRx = Pattern(SendWords, @"^\s*");
}
