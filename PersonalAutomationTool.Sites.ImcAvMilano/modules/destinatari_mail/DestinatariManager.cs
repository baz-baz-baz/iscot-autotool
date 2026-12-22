using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Percorsi;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.DestinatariMail
{
    public class EmailActionConfig : ViewModelBase
    {
        private string _actionName = string.Empty;
        public string ActionName
        {
            get => _actionName;
            set => SetProperty(ref _actionName, value);
        }

        private string _toRecipients = string.Empty;
        public string ToRecipients
        {
            get => _toRecipients;
            set => SetProperty(ref _toRecipients, value);
        }

        private string _ccRecipients = string.Empty;
        public string CcRecipients
        {
            get => _ccRecipients;
            set => SetProperty(ref _ccRecipients, value);
        }
    }

    public class TrainConfig : ViewModelBase
    {
        private string _trainName = string.Empty;
        public string TrainName
        {
            get => _trainName;
            set => SetProperty(ref _trainName, value);
        }

        private ObservableCollection<EmailActionConfig> _actions = [];
        public ObservableCollection<EmailActionConfig> Actions
        {
            get => _actions;
            set => SetProperty(ref _actions, value);
        }
    }

    public static class DestinatariManager
    {
        private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

        // Cache del solo TESTO del file, validata su data di modifica + dimensione.
        // Il JSON continua a essere deserializzato a ogni chiamata, quindi ogni chiamante
        // riceve come prima un grafo di oggetti indipendente (le modifiche non salvate nella
        // schermata "Destinatari Mail" restano invisibili alla generazione email, esattamente
        // come nel comportamento originale). Ciò che si risparmia è la lettura da disco,
        // che avveniva a ogni email generata e a ogni lettura di destinatari.
        private static readonly object _cacheLock = new();
        private static string? _cachedJson;
        private static DateTime _cachedWriteTimeUtc;
        private static long _cachedLength = -1;

        private static string GetConfigPath() => PercorsiMilano.DataFile("destinatari.json");

        private static string? ReadConfigJson(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return null;

                lock (_cacheLock)
                {
                    if (_cachedJson != null &&
                        _cachedLength == info.Length &&
                        _cachedWriteTimeUtc == info.LastWriteTimeUtc)
                    {
                        return _cachedJson;
                    }

                    string json = File.ReadAllText(path);
                    _cachedJson = json;
                    _cachedLength = info.Length;
                    _cachedWriteTimeUtc = info.LastWriteTimeUtc;
                    return json;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Alla disattivazione di Milano: nessun file in cache, nessun destinatario predefinito in memoria.</summary>
        internal static void Azzera()
        {
            InvalidateCache();
            Predefiniti = null;
        }

        private static void InvalidateCache()
        {
            lock (_cacheLock)
            {
                _cachedJson = null;
                _cachedLength = -1;
                _cachedWriteTimeUtc = default;
            }
        }

        public static ObservableCollection<TrainConfig> LoadConfig()
        {
            ObservableCollection<TrainConfig>? data = null;
            string path = GetConfigPath();
            string? json = ReadConfigJson(path);
            if (json != null)
            {
                try
                {
                    data = JsonSerializer.Deserialize<ObservableCollection<TrainConfig>>(json);
                }
                catch { }
            }

            if (data == null || data.Count == 0)
            {
                data = GenerateDefaultConfig();

                // Predefiniti non ancora arrivati da SharePoint (lettura in corso, OneDrive offline): la struttura serve
                // subito, ma salvarla vuota la renderebbe definitiva — il file si crea quando i predefiniti ci sono.
                // Un file che c'è ma ora non si legge (bloccato, accesso negato) non si riscrive: dentro ci sono i dati dell'utente.
                if (Predefiniti is not null && !IlleggibileOra(path, json)) SaveConfig(data);
                return data;
            }

            bool changed = MigrateLegacyTrainName(data, "ETR1000FH", "ETR1001FH");
            changed |= ApplyKnownRecipientUpdates(data);

            if (changed)
            {
                SaveConfig(data);
            }

            return data;
        }

        /// <summary>
        /// Destinatari predefiniti e aggiornamenti noti: indirizzi reali, quindi fuori dal codice e dall'eseguibile
        /// pubblici. Li imposta <see cref="PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi.FonteDestinatari"/> dopo averli
        /// letti dalla cartella SharePoint condivisa, o dal suo ultimo snapshot locale (§6.1-sexagies-quinquies di
        /// PROJECT_MEMORY.md); i test li sostituiscono
        /// con indirizzi finti. <see langword="null"/> finché non sono arrivati: azioni con destinatari vuoti, nessun
        /// aggiornamento, e <see cref="LoadConfig"/> non crea <c>destinatari.json</c>.
        /// </summary>
        internal static DatiDestinatariPredefiniti? Predefiniti
        {
            get => Volatile.Read(ref _predefiniti);
            set => Volatile.Write(ref _predefiniti, value);
        }
        private static DatiDestinatariPredefiniti? _predefiniti;

        /// <summary>
        /// Applica gli aggiornamenti noti di <see cref="Predefiniti"/> — i destinatari "Passaggio di consegne" cambiati
        /// dal committente per E404P, ETR700 ed ETR1000 (Sprint 33, PROJECT_MEMORY.md §6.1-tricies-quinquies). Coppia
        /// vecchio/nuovo valore, non solo il nuovo: aggiorna solo le voci ancora al valore di default precedente,
        /// esattamente come <see cref="MigrateLegacyTrainName"/> fa per il rename di flotta. Un <c>destinatari.json</c>
        /// già personalizzato a mano dal tecnico su questa azione resta intatto.
        /// Restituisce <see langword="true"/> se ha modificato almeno un'azione.
        /// </summary>
        internal static bool ApplyKnownRecipientUpdates(ObservableCollection<TrainConfig> config)
        {
            bool changed = false;

            foreach (var (trainName, actionName, oldTo, oldCc, newTo, newCc) in (Predefiniti ?? DatiDestinatariPredefiniti.Vuoti).Aggiornamenti)
            {
                var train = config.FirstOrDefault(t => t.TrainName.Equals(trainName, StringComparison.OrdinalIgnoreCase));
                var action = train?.Actions.FirstOrDefault(a => a.ActionName.Equals(actionName, StringComparison.OrdinalIgnoreCase));
                if (action == null) continue;
                if (action.ToRecipients != oldTo || action.CcRecipients != oldCc) continue;

                action.ToRecipients = newTo;
                action.CcRecipients = newCc;
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// Rinomina in-place la voce <paramref name="legacyName"/> in <paramref name="newName"/>,
        /// preservando i destinatari già personalizzati a mano dal tecnico. Usata per il rename
        /// "ETR1000FH" → "ETR1001FH" (quest'ultimo è il valore reale della colonna `tipo` in
        /// flotte.db, PROJECT_MEMORY.md §5.3-bis): un file destinatari.json già in uso su una
        /// macchina reale contiene ancora la vecchia chiave, che senza questa migrazione non
        /// corrisponderebbe più al tipo treno inviato dalla UI dopo il rename, lasciando "A:"/"CC:"
        /// vuoti in una mail reale. Non fa nulla se la voce nuova esiste già (nessun doppione), né se
        /// la voce legacy non c'è.
        /// </summary>
        internal static bool MigrateLegacyTrainName(ObservableCollection<TrainConfig> config, string legacyName, string newName)
        {
            var legacy = config.FirstOrDefault(t => t.TrainName.Equals(legacyName, StringComparison.OrdinalIgnoreCase));
            if (legacy == null) return false;

            bool newAlreadyPresent = config.Any(t => t.TrainName.Equals(newName, StringComparison.OrdinalIgnoreCase));
            if (newAlreadyPresent) return false;

            legacy.TrainName = newName;
            return true;
        }

        /// <summary>Una scrittura alla volta: il salvataggio dell'utente e l'aggiornamento da SharePoint non si incrociano.</summary>
        private static readonly object _scrittura = new();

        /// <summary>Sostituisce <c>destinatari.json</c> in un colpo solo: chi lo legge non lo trova mai a metà.</summary>
        public static void SaveConfig(ObservableCollection<TrainConfig> config)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(config, _jsonOptions);
            lock (_scrittura)
            {
                ScritturaAtomica.Scrivi(GetConfigPath(), json);
                InvalidateCache();
            }
        }

        private static bool IlleggibileOra(string percorso, string? json) => json is null && File.Exists(percorso);

        /// <summary>Rilegge la configurazione, la passa a <paramref name="modifica"/> e la salva se questa dice di averla cambiata.</summary>
        /// <exception cref="IOException">Il file c'è ma non si legge: non viene toccato.</exception>
        internal static void Modifica(Func<ObservableCollection<TrainConfig>, bool> modifica)
        {
            ArgumentNullException.ThrowIfNull(modifica);
            lock (_scrittura)
            {
                string percorso = GetConfigPath();
                if (IlleggibileOra(percorso, ReadConfigJson(percorso))) throw new IOException("destinatari.json non si legge");
                var config = LoadConfig();
                if (modifica(config)) SaveConfig(config);
            }
        }

        public static EmailActionConfig? GetRecipients(string trainType, string actionName)
        {
            var config = LoadConfig();
            if (string.IsNullOrWhiteSpace(trainType)) return null;

            string cleanInput = trainType.Replace(" ", "").ToUpperInvariant();

            foreach (var train in config)
            {
                string cleanTrain = train.TrainName.Replace(" ", "").ToUpperInvariant();
                bool match = cleanTrain == cleanInput;
                if (!match)
                {
                    if ((cleanInput.Contains("500") || cleanInput.Contains("404")) && (cleanTrain.Contains("500") || cleanTrain.Contains("404")))
                        match = true;
                }

                if (match)
                {
                    var act = train.Actions.FirstOrDefault(a => a.ActionName.Equals(actionName, StringComparison.OrdinalIgnoreCase));
                    if (act != null) return act;
                }
            }

            return null;
        }

        /// <summary>
        /// Flotte e azioni del <c>destinatari.json</c> creato al primo avvio, nell'ordine di sempre. Solo la struttura:
        /// i destinatari vengono da <see cref="Predefiniti"/>.
        /// </summary>
        private static readonly (string Flotta, string[] Azioni)[] StrutturaPredefinita =
        [
            ("E404P", ["Passaggio di consegne", "Chiusura Ticket", "Log Dump", "Scadenza 6 Mesi", "Scadenza 12 Mesi", "Scadenza V.I", "Scadenza V.T", "R2"]),
            ("ETR700", ["Passaggio di consegne", "Chiusura Ticket"]),
            ("ETR1000", ["Passaggio di consegne", "Chiusura Ticket", "Scadenza 6 mesi", "Scadenza 12 mesi", "3R1"]),
            ("ETR1000IF", ["Passaggio di consegne", "Chiusura Ticket", "Scadenza 6 mesi", "Scadenza 12 mesi", "Scadenze Francesi"]),
            ("ETR1001FH", ["Passaggio di consegne", "Chiusura Ticket", "Scadenza 6 mesi", "Scadenza 12 mesi"]),
        ];

        private static ObservableCollection<TrainConfig> GenerateDefaultConfig()
        {
            var predefiniti = Predefiniti ?? DatiDestinatariPredefiniti.Vuoti;
            var config = new ObservableCollection<TrainConfig>();
            foreach (var (flotta, azioni) in StrutturaPredefinita)
            {
                var treno = new TrainConfig { TrainName = flotta };
                foreach (string azione in azioni)
                {
                    var destinatari = predefiniti.Trova(flotta, azione);
                    treno.Actions.Add(new EmailActionConfig
                    {
                        ActionName = azione,
                        ToRecipients = destinatari?.A ?? string.Empty,
                        CcRecipients = destinatari?.Cc ?? string.Empty,
                    });
                }
                config.Add(treno);
            }
            return config;
        }
    }
}
