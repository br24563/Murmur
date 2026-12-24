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
        foreach (var c in s.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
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

    private static readonly string[] RiskyWords =
    [
        // Czech
        "odesl*", "poslat", "pošli", "pošlete", "přeposl*", "přepošl*", "odpovědět všem", "smaz*", "smaž*", "vymaz*", "vymaž*",
        "odstran*", "odstraň*", "koš", "koše", "koši", "zahod*", "neukládat", "neukládej*", "zaplat*", "platb*", "koupit", "kup", "kupte",
        "nakoup*", "objedn*", "pokladn*", "předplat*", "zrušit odběr", "převést", "převeď*", "převod*", "darov*", "publik*",
        "zveřejn*", "sdílet", "sdílej*", "pozvat", "pozvi*", "potvrd*", "potvrď*", "schval*", "schvál*", "přijmout", "přijímám",
        "souhlas*", "autoriz*", "povol*", "udělit", "nainstal*", "instalovat", "odinstal*", "resetovat", "obnovit nastavení",
        "formátovat", "naformát*", "odhlás*", "odebrat", "odeber*", "zaplac*", "vypnout", "restartovat", "sloučit", "přepsat", "nahradit", "nahraď*",
        // Slovak
        "odosl*", "odošl*", "zmaz*", "zmaž*", "kôš", "koša", "zaplať*", "kúpiť", "kúp", "kúpte", "predplat*", "previesť", "prevod*",
        "zdieľ*", "pozvať", "súhlas*", "prijať", "odinštal*", "nainštal*", "odhlás*", "vypnúť", "reštartovať", "zlúčiť", "prepísať",
        // German
        "senden", "sende", "absenden", "abschicken", "schicken", "versend*", "allen antworten", "weiterleiten", "lösch*", "entfern*",
        "papierkorb", "verwerf*", "nicht speichern", "bezahl*", "zahlen", "zahlungspflichtig*", "kauf", "kaufen", "kaufe", "bestell*", "zur kasse",
        "kasse", "abonnier*", "kündig*", "überweis*", "abheben", "spenden", "einreichen", "veröffentlich*", "posten", "teilen",
        "einladen", "bestätig*", "genehmig*", "akzeptier*", "zustimm*", "autorisier*", "erlaub*", "gewähr*", "installier*",
        "deinstallier*", "zurücksetz*", "formatier*", "abmeld*", "herunterfahr*", "neu starten", "neustart*", "zusammenführ*",
        "überschreib*", "ersetz*", "ausloggen",
        // Polish
        "wyślij", "wysłać", "wyślę", "przekaż dalej", "odpowiedz wszystkim", "usuń", "usun*", "kosz", "odrzuć", "nie zapisuj",
        "zapłać", "zapłac*", "płatnoś*", "kup", "kupić", "kupuj*", "zamów", "zamówi*", "zamówienie", "subskryb*", "przelew*",
        "przelej", "wypłać", "wypłac*", "przekaż darowiznę", "opublikuj*", "udostępnij*", "zaproś", "zapros*", "potwierdź*",
        "potwierdz*", "zatwierdź*", "zatwierdz*", "akceptuj*", "zgadzam się", "autoryzuj*", "zezwól", "zezwol*", "zainstaluj*",
        "odinstaluj*", "resetuj*", "sformatuj*", "wyloguj*", "wyłącz*", "uruchom ponownie", "scal", "scalić", "nadpisz*", "zastąp*", "prześlij", "przesłać",
        // French
        "envoyer", "envoie", "envoyez", "répondre à tous", "transférer", "supprim*", "effac*", "corbeille", "ne pas enregistrer",
        "payer", "paie*", "paiement", "achet*", "commander", "passer la commande", "s'abonner", "se désabonner", "virement",
        "retirer", "faire un don", "soumettre", "publier", "partager", "inviter", "confirm*", "approuv*", "accepter", "j'accepte",
        "autoris*", "installer", "désinstaller", "réinitialis*", "formater", "se déconnecter", "déconnexion", "éteindre",
        "redémarrer", "fusionner", "écraser", "remplacer", "valider", "régler", "acheter",
        // Spanish
        "enviar", "envía", "responder a todos", "reenviar", "elimin*", "borrar", "borra", "papelera", "descartar", "no guardar",
        "pagar", "paga", "comprar", "compre", "realizar pedido", "tramitar pedido", "suscrib*", "transferir", "retirar", "donar", "publicar",
        "compartir", "invitar", "confirmar", "aprobar", "aceptar", "autorizar", "permitir", "instalar", "desinstalar",
        "restablecer", "formatear", "cerrar sesión", "apagar", "reiniciar", "fusionar", "sobrescribir", "reemplazar", "hacer pedido", "compra",
        // Italian
        "invia", "inviare", "rispondi a tutti", "inoltra", "elimina", "cancella", "cestino", "scarta", "non salvare", "pagare",
        "acquista", "compra", "ordina", "procedi all'ordine", "cassa", "abbonati", "trasferisci", "preleva", "dona", "pubblica",
        "condividi", "invita", "conferma", "approva", "accetta", "autorizza", "consenti", "installa", "disinstalla", "ripristina",
        "formatta", "disconnetti", "spegni", "riavvia", "unisci", "sovrascrivi", "sostituisci", "paga", "rimuovi", "esci",
        // Portuguese
        "encaminhar", "excluir", "apagar", "lixeira", "não salvar", "não guardar", "finalizar compra", "assinar", "sacar", "doar",
        "compartilhar", "partilhar", "convidar", "aceitar", "redefinir", "formatar", "terminar sessão", "desligar", "mesclar",
        "substituir", "sobrescrever", "enviar", "remover", "deletar", "pagamento", "pagar", "comprar", "sair", "assin*",
        // Dutch
        "verzenden", "verstuur", "versturen", "allen beantwoorden", "doorsturen", "verwijder*", "prullenbak", "niet bewaren",
        "betaal", "betalen", "kopen", "koop", "bestel*", "afrekenen", "abonneer*", "overmaken", "doneer*", "publiceer*", "delen",
        "uitnodigen", "bevestig*", "goedkeur*", "accepteer*", "akkoord", "toestaan", "installeer*", "herstellen", "formatteer*",
        "afmelden", "uitloggen", "uitschakelen", "herstarten", "samenvoegen", "overschrijven", "vervangen", "wissen", "opzeggen",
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

    private static readonly Regex RiskyRx = Pattern(RiskyWords), RunsRx = Pattern(RunsWords), SendsRx = Pattern(SendWords, @"^\s*");
}
