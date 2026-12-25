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
        .. StepWords, "go", "done", "save", "save *", "close", "accept", "submit", "update", "create", "add", "start", "open",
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

    private static readonly Regex AnswersRx = Whole(AnswerWords), MayAnswerRx = Whole(MayAnswerWords), CancelsRx = Whole(CancelWords), StepsRx = Whole(StepWords), SizesRx = Whole(SizeWords),
        ToRx = Whole(["to", "to *", "recipient", "recipients", "komu", "an", "do", "à", "a", "para", "aan"]), CopiesRx = Whole(["cc", "bcc", "cc *", "bcc *", "kopie", "skrytá", "cci", "cco", "ccn"]),
        SecretRx = new("^(enter |your |card )*pin$|^(?!search|find|hledat|suche)" + ".*" + Pattern(SecretWords), RegexOptions.CultureInvariant);

    /// <summary>The whole name must be one of these. An entry ending in * matches longer names too.</summary>
    private static Regex Whole(string[] entries) => new("^(?:" + string.Join("|", entries.Select(e => Regex.Escape(Fold(e.TrimEnd('*'))) + (e.EndsWith('*') ? ".*" : ""))) + ")$", RegexOptions.CultureInvariant);

    private static readonly Regex RiskyRx = Pattern(RiskyWords), RunsRx = Pattern(RunsWords), SendsRx = Pattern(SendWords, @"^\s*");
}
