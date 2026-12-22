using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>
    /// I destinatari delle mail per flotta e azione: <c>destinatari_predefiniti.json</c> su SharePoint, <c>destinatari.json</c>
    /// qui. Un'azione che SharePoint non nomina resta com'è: le azioni le decide il programma, non il file.
    /// </summary>
    internal sealed class FonteDestinatari(string cartellaSnapshot, string percorsoLocale)
        : FonteCondivisa("Destinatari", CartellaCondivisa.NomeDestinatari, cartellaSnapshot)
    {
        private Dictionary<string, (string A, string Cc)>? _base;

        public override bool LocaleVuota() => !File.Exists(percorsoLocale);

        protected override void Ricorda(byte[] contenuto)
        {
            var dati = Valida(contenuto);
            DestinatariManager.Predefiniti = dati;
            _base = Voci(dati);
        }

        public override IReadOnlyList<string> ModificheLocali()
        {
            if (_base is not { } condivisi || LocaleVuota()) return [];
            var locali = Voci(DestinatariManager.LoadConfig());
            return FusioneATreVie.Fondi(null, locali, ConLeSoloLocali(condivisi, locali)).DifferenzeInOrdine();
        }

        protected override void Applica(byte[] contenuto, bool vinceSharePoint)
        {
            var dati = Valida(contenuto);
            var condivisi = Voci(dati);

            var precedenti = DestinatariManager.Predefiniti;
            DestinatariManager.Predefiniti = dati;
            try
            {
                // Senza il file, LoadConfig lo crea con i destinatari appena ricevuti: resta solo da aggiungere le azioni nuove.
                DestinatariManager.Modifica(configurazione =>
                {
                    var locali = Voci(configurazione);
                    var fusione = FusioneATreVie.Fondi(
                        _base ?? MaiToccati(dati, locali), locali, ConLeSoloLocali(condivisi, locali), vinceSharePoint);
                    foreach (var (chiave, valore) in fusione.DaScrivere) Scrivi(configurazione, chiave, valore);
                    return fusione.Cambia;
                });
            }
            catch
            {
                DestinatariManager.Predefiniti = precedenti;
                throw;
            }

            _base = condivisi;
        }

        /// <summary>
        /// Senza snapshot, le voci ancora al valore vecchio o nuovo di un cambio già distribuito: le ha scritte il programma, non
        /// l'utente. Ogni altra differenza vale come modifica fatta a mano.
        /// </summary>
        private static Dictionary<string, (string, string)> MaiToccati(DatiDestinatariPredefiniti dati, Dictionary<string, (string A, string Cc)> locali)
        {
            var intatti = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (var cambio in dati.Aggiornamenti)
            {
                string chiave = Chiave(cambio.Flotta, cambio.Azione);
                if (locali.TryGetValue(chiave, out var attuale) &&
                    (attuale == Voce(cambio.VecchioA, cambio.VecchioCc) || attuale == Voce(cambio.NuovoA, cambio.NuovoCc)))
                    intatti[chiave] = attuale;
            }
            return intatti;
        }

        private static Dictionary<string, (string A, string Cc)> ConLeSoloLocali(
            Dictionary<string, (string A, string Cc)> condivisi, Dictionary<string, (string A, string Cc)> locali)
        {
            var tutti = new Dictionary<string, (string A, string Cc)>(condivisi, StringComparer.OrdinalIgnoreCase);
            foreach (var (chiave, valore) in locali) tutti.TryAdd(chiave, valore);
            return tutti;
        }

        // ------------------------------------------------------------------ voci

        private const string Separatore = " · ";

        private static string Chiave(string flotta, string azione) => flotta.Trim() + Separatore + azione.Trim();

        private static (string A, string Cc) Voce(string a, string cc) => (a.Trim(), cc.Trim());

        private static Dictionary<string, (string A, string Cc)> Voci(DatiDestinatariPredefiniti dati) =>
            dati.Destinatari.ToDictionary(d => Chiave(d.Flotta, d.Azione), d => Voce(d.A, d.Cc), StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, (string A, string Cc)> Voci(IEnumerable<TrainConfig> configurazione)
        {
            var voci = new Dictionary<string, (string A, string Cc)>(StringComparer.OrdinalIgnoreCase);
            foreach (var treno in configurazione)
                foreach (var azione in treno.Actions)
                    voci.TryAdd(Chiave(treno.TrainName, azione.ActionName), Voce(azione.ToRecipients, azione.CcRecipients));
            return voci;
        }

        private static void Scrivi(ObservableCollection<TrainConfig> configurazione, string chiave, (string A, string Cc) valore)
        {
            int taglio = chiave.IndexOf(Separatore, StringComparison.Ordinal);
            string flotta = chiave[..taglio], nome = chiave[(taglio + Separatore.Length)..];

            var treno = configurazione.FirstOrDefault(t => t.TrainName.Trim().Equals(flotta, StringComparison.OrdinalIgnoreCase));
            if (treno is null) configurazione.Add(treno = new TrainConfig { TrainName = flotta });
            var azione = treno.Actions.FirstOrDefault(a => a.ActionName.Trim().Equals(nome, StringComparison.OrdinalIgnoreCase));
            if (azione is null) treno.Actions.Add(azione = new EmailActionConfig { ActionName = nome });
            azione.ToRecipients = valore.A;
            azione.CcRecipients = valore.Cc;
        }

        // ------------------------------------------------------------------ validazione

        internal static DatiDestinatariPredefiniti Valida(byte[] contenuto)
        {
            DatiDestinatariPredefiniti dati;
            try
            {
                // Con o senza BOM: il file si modifica anche con il Blocco note.
                using var testo = new StreamReader(new MemoryStream(contenuto), Encoding.UTF8);
                dati = DatiDestinatariPredefiniti.Analizza(testo.ReadToEnd());
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"JSON non valido ({ex.Message})", ex);
            }

            if (dati.Destinatari.All(d => d.A.Trim().Length == 0)) throw new InvalidDataException("nessun destinatario nel file");

            var viste = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var voce in dati.Destinatari)
            {
                string chiave = Chiave(voce.Flotta, voce.Azione);
                if (!viste.Add(chiave)) throw new InvalidDataException($"«{chiave}» compare due volte");
                if (!Indirizzi(voce.A) || !Indirizzi(voce.Cc)) throw new InvalidDataException($"«{chiave}» ha un indirizzo email non valido");
            }
            return dati;
        }

        /// <summary>Indirizzi separati da punto e virgola o virgola, anche come <c>Nome &lt;indirizzo&gt;</c>. Vuoto va bene.</summary>
        private static bool Indirizzi(string elenco) => elenco
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(i => FonteRubrica.EIndirizzo(i.EndsWith('>') && i.LastIndexOf('<') is int da and >= 0 ? i[(da + 1)..^1] : i));
    }
}
