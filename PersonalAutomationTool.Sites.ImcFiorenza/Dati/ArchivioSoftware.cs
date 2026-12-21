using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>La versione corrente di una famiglia software su un treno, com'è nel database.</summary>
    /// <param name="Versione">Quella che vale: verificata dall'utente se c'è, altrimenti scelta dall'import.</param>
    /// <param name="VersioneReport">Quella scelta dall'ultimo import.</param>
    /// <param name="Avviso">Perché va verificata; null se non serve.</param>
    /// <param name="VerificataIl">Quando l'utente l'ha confermata o corretta; null se vale quella dell'import.</param>
    public sealed record SoftwareTreno(
        long Id, string Famiglia, string Versione, string VersioneReport, string ValoreOriginale, int RigaReport, DateOnly? DataReport,
        string Descrizione, string? Avviso, DateTime? VerificataIl)
    {
        public bool DaVerificare => Avviso is not null;
    }

    /// <summary>Un treno del database con la sua famiglia software; <paramref name="Software"/> è null se non ne ha.</summary>
    public sealed record TrenoRegistrato(long Id, string Flotta, string Numero, SoftwareTreno? Software);

    /// <summary>L'ultimo import riuscito.</summary>
    public sealed record ImportazioneRegistrata(DateTime EseguitaIl, string NomeFile, int RigheLette, int Treni);

    /// <summary>Che cosa ha fatto un import.</summary>
    /// <param name="Retrocessi">Treni la cui versione è più vecchia di quella dell'import precedente, es. <c>ETR421 42 (02.02 → 00.00.0009)</c>.</param>
    /// <param name="NonNelReport">Treni del database che il file non nomina: restano com'erano.</param>
    public sealed record EsitoImportazione(
        string NomeFile, int RigheLette, int Treni, int Nuovi, int Cambiati, int RigheEscluse, IReadOnlyList<string> Retrocessi, IReadOnlyList<string> NonNelReport);

    /// <summary>
    /// Il software dei treni di IMC Fiorenza nel database del cantiere: l'import del report interventi, la lettura e le
    /// verifiche fatte a mano.
    ///
    /// <para>
    /// <b>Import ripetibile.</b> <see cref="Importa"/> ricalcola tutto dal file e aggiorna i treni che nomina, in una sola
    /// transazione: rifatto con lo stesso file non cambia nulla, e se qualcosa va storto il database resta com'era. Le
    /// versioni verificate a mano vincono sempre; se dopo la verifica il report ne registra una più recente, il treno torna
    /// «da verificare». Un treno che il file non nomina non si cancella.
    /// </para>
    /// </summary>
    public sealed class ArchivioSoftware
    {
        private const string FormatoIstante = "yyyy-MM-ddTHH:mm:ss";
        private const string FormatoData = "yyyy-MM-dd";

        private readonly DatabaseFiorenza _database;

        /// <param name="database">Già preparato (<see cref="DatabaseFiorenza.Prepara()"/>).</param>
        public ArchivioSoftware(DatabaseFiorenza database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        // ------------------------------------------------------------------ import

        /// <summary>Legge il report, sceglie le versioni e aggiorna il database.</summary>
        /// <exception cref="ReportNonValidoException">Il file non è un report interventi; il database non è stato toccato.</exception>
        /// <exception cref="IOException">Il file non si può leggere.</exception>
        /// <exception cref="UnauthorizedAccessException">Il file non si può leggere.</exception>
        /// <exception cref="SqliteException">Il database non si può scrivere: è rimasto com'era.</exception>
        public EsitoImportazione Importa(string percorso) => Importa(LettoreReportInterventi.Leggi(percorso), DateTime.Now);

        internal EsitoImportazione Importa(ReportInterventi report, DateTime adesso)
        {
            var analisi = AnalisiReport.Analizza(report);
            if (analisi.Treni.Count == 0)
                throw new ReportNonValidoException($"«{report.NomeFile}» non contiene treni delle flotte di IMC Fiorenza.");

            using var connessione = _database.ApriConnessione();
            using var transazione = connessione.BeginTransaction(deferred: false);

            var prima = LeggiTreni(connessione, transazione).ToDictionary(t => (t.Flotta, t.Numero));
            long importazione = Scalare(connessione, transazione,
                "INSERT INTO importazioni (eseguita_il, nome_file, impronta, righe_lette, treni) VALUES ($quando, $file, $impronta, $righe, $treni) RETURNING id;",
                ("$quando", adesso.ToString(FormatoIstante, CultureInfo.InvariantCulture)), ("$file", report.NomeFile), ("$impronta", report.Impronta),
                ("$righe", report.Righe.Count), ("$treni", analisi.Treni.Count));

            var flotte = new Dictionary<string, long>(StringComparer.Ordinal);
            var retrocessi = new List<string>();
            int nuovi = 0, cambiati = 0;
            foreach (var treno in analisi.Treni)
            {
                if (!flotte.TryGetValue(treno.Flotta, out long flotta))
                    flotte[treno.Flotta] = flotta = IdFlotta(connessione, transazione, treno.Flotta);

                var registrato = prima.GetValueOrDefault((treno.Flotta, treno.Numero));
                if (registrato is null) nuovi++;
                long id = registrato?.Id ?? Scalare(connessione, transazione,
                    "INSERT INTO treni (flotta_id, numero) VALUES ($flotta, $numero) RETURNING id;", ("$flotta", flotta), ("$numero", treno.Numero));

                if (treno.Software is not { } scelta) continue;

                if (registrato?.Software is { } corrente && corrente.VersioneReport != scelta.Versione)
                {
                    cambiati++;
                    if (CatalogoSoftware.Livello(scelta.Famiglia, scelta.Versione) < CatalogoSoftware.Livello(scelta.Famiglia, corrente.VersioneReport))
                        retrocessi.Add($"{treno.Flotta} {treno.Numero} ({corrente.VersioneReport} → {scelta.Versione})");
                }

                SalvaSoftware(connessione, transazione, id, importazione, scelta, registrato?.Software);
            }

            // Il dettaglio serve a controllare l'ultimo import; di quelli prima resta la riga in importazioni.
            Esegui(connessione, transazione, "DELETE FROM righe_escluse;");
            foreach (var riga in analisi.Escluse)
            {
                Esegui(connessione, transazione,
                    "INSERT INTO righe_escluse (importazione_id, riga, flotta, treno, valore, motivo) VALUES ($importazione, $riga, $flotta, $treno, $valore, $motivo);",
                    ("$importazione", importazione), ("$riga", riga.Riga), ("$flotta", riga.Flotta), ("$treno", riga.Treno), ("$valore", riga.Valore), ("$motivo", riga.Motivo));
            }

            transazione.Commit();

            var nelReport = analisi.Treni.Select(t => (t.Flotta, t.Numero)).ToHashSet();
            return new EsitoImportazione(
                report.NomeFile, report.Righe.Count, analisi.Treni.Count, nuovi, cambiati, analisi.Escluse.Count, retrocessi,
                prima.Keys.Where(t => !nelReport.Contains(t)).Select(t => $"{t.Flotta} {t.Numero}").ToList());
        }

        private static long IdFlotta(SqliteConnection connessione, SqliteTransaction transazione, string nome)
        {
            Esegui(connessione, transazione,
                "INSERT INTO flotte (nome, descrizione) VALUES ($nome, $descrizione) ON CONFLICT (nome) DO NOTHING;",
                ("$nome", nome), ("$descrizione", $"Software {CatalogoSoftware.FamigliaDi(nome)}"));
            return Scalare(connessione, transazione, "SELECT id FROM flotte WHERE nome = $nome;", ("$nome", nome));
        }

        private static void SalvaSoftware(SqliteConnection connessione, SqliteTransaction transazione, long treno, long importazione,
                                          SceltaSoftware scelta, SoftwareTreno? registrato)
        {
            string? avviso = null;
            if (registrato is { VerificataIl: not null } &&
                CatalogoSoftware.Livello(scelta.Famiglia, scelta.UltimaVersione) > CatalogoSoftware.Livello(scelta.Famiglia, registrato.Versione))
            {
                avviso = $"Dopo la verifica ({registrato.Versione}) il report registra {scelta.UltimaVersione}.";
            }

            Esegui(connessione, transazione,
                """
                INSERT INTO software_treno (treno_id, famiglia, versione_report, valore_originale, riga_report, data_report, descrizione, motivo_verifica, importazione_id)
                VALUES ($treno, $famiglia, $versione, $originale, $riga, $data, $descrizione, $motivo, $importazione)
                ON CONFLICT (treno_id, famiglia) DO UPDATE SET
                    versione_report  = excluded.versione_report,
                    valore_originale = excluded.valore_originale,
                    riga_report      = excluded.riga_report,
                    data_report      = excluded.data_report,
                    descrizione      = excluded.descrizione,
                    motivo_verifica  = excluded.motivo_verifica,
                    importazione_id  = excluded.importazione_id,
                    avviso_verifica  = $avviso;
                """,
                ("$treno", treno), ("$famiglia", scelta.Famiglia), ("$versione", scelta.Versione), ("$originale", scelta.ValoreOriginale), ("$riga", scelta.Riga),
                ("$data", scelta.Data?.ToString(FormatoData, CultureInfo.InvariantCulture)), ("$descrizione", scelta.Descrizione), ("$motivo", scelta.Motivo),
                ("$importazione", importazione), ("$avviso", avviso));
        }

        // ------------------------------------------------------------------ verifiche a mano

        /// <summary>L'utente ha controllato il treno: vale <paramref name="versione"/>, uguale o diversa da quella dell'import.</summary>
        /// <exception cref="ArgumentException">La versione non è della famiglia di quel software.</exception>
        public void Verifica(SoftwareTreno software, string versione) => Verifica(software, versione, DateTime.Now);

        internal void Verifica(SoftwareTreno software, string versione, DateTime adesso)
        {
            ArgumentNullException.ThrowIfNull(software);
            if (CatalogoSoftware.Livello(software.Famiglia, versione) < 0)
                throw new ArgumentException($"«{versione}» non è una versione di {software.Famiglia}.", nameof(versione));

            AggiornaVerifica(software.Id, versione, adesso.ToString(FormatoIstante, CultureInfo.InvariantCulture));
        }

        /// <summary>Toglie la verifica: torna a valere la versione dell'ultimo import, con i suoi dubbi.</summary>
        public void AnnullaVerifica(SoftwareTreno software)
        {
            ArgumentNullException.ThrowIfNull(software);
            AggiornaVerifica(software.Id, null, null);
        }

        private void AggiornaVerifica(long id, string? versione, string? quando)
        {
            using var connessione = _database.ApriConnessione();
            int righe = Esegui(connessione, null,
                "UPDATE software_treno SET versione_verificata = $versione, verificata_il = $quando, avviso_verifica = NULL WHERE id = $id;",
                ("$versione", versione), ("$quando", quando), ("$id", id));
            if (righe != 1) throw new InvalidOperationException("Il treno non è più nel database: ricarica la pagina.");
        }

        // ------------------------------------------------------------------ lettura

        /// <summary>Tutti i treni, per flotta e numero.</summary>
        public IReadOnlyList<TrenoRegistrato> LeggiTreni()
        {
            using var connessione = _database.ApriConnessione();
            return LeggiTreni(connessione, null);
        }

        private static List<TrenoRegistrato> LeggiTreni(SqliteConnection connessione, SqliteTransaction? transazione)
        {
            using var comando = Comando(connessione, transazione,
                """
                SELECT t.id, f.nome, t.numero,
                       s.id, s.famiglia, s.versione, s.versione_report, s.valore_originale, s.riga_report, s.data_report, s.descrizione,
                       CASE WHEN s.da_verificare THEN COALESCE(s.avviso_verifica, s.motivo_verifica) END, s.verificata_il
                FROM treni t
                JOIN flotte f ON f.id = t.flotta_id
                LEFT JOIN software_treno s ON s.treno_id = t.id
                ORDER BY f.id, t.numero;
                """);
            using var lettore = comando.ExecuteReader();
            var treni = new List<TrenoRegistrato>();
            while (lettore.Read())
            {
                SoftwareTreno? software = lettore.IsDBNull(3) ? null : new SoftwareTreno(
                    lettore.GetInt64(3), lettore.GetString(4), lettore.GetString(5), lettore.GetString(6), lettore.GetString(7), lettore.GetInt32(8),
                    Testo(lettore, 9) is string data ? DateOnly.ParseExact(data, FormatoData, CultureInfo.InvariantCulture) : null,
                    lettore.GetString(10), Testo(lettore, 11),
                    Testo(lettore, 12) is string quando ? DateTime.ParseExact(quando, FormatoIstante, CultureInfo.InvariantCulture) : null);
                treni.Add(new TrenoRegistrato(lettore.GetInt64(0), lettore.GetString(1), lettore.GetString(2), software));
            }

            return treni;
        }

        /// <summary>L'ultimo import; null se il report non è mai stato importato.</summary>
        public ImportazioneRegistrata? LeggiUltimaImportazione()
        {
            using var connessione = _database.ApriConnessione();
            using var comando = Comando(connessione, null, "SELECT eseguita_il, nome_file, righe_lette, treni FROM importazioni ORDER BY id DESC LIMIT 1;");
            using var lettore = comando.ExecuteReader();
            return lettore.Read()
                ? new ImportazioneRegistrata(DateTime.ParseExact(lettore.GetString(0), FormatoIstante, CultureInfo.InvariantCulture),
                    lettore.GetString(1), lettore.GetInt32(2), lettore.GetInt32(3))
                : null;
        }

        /// <summary>Le righe che l'ultimo import non ha usato, nell'ordine del file.</summary>
        public IReadOnlyList<RigaEsclusa> LeggiRigheEscluse()
        {
            using var connessione = _database.ApriConnessione();
            using var comando = Comando(connessione, null, "SELECT riga, flotta, treno, valore, motivo FROM righe_escluse ORDER BY riga, id;");
            using var lettore = comando.ExecuteReader();
            var righe = new List<RigaEsclusa>();
            while (lettore.Read())
                righe.Add(new RigaEsclusa(lettore.GetInt32(0), lettore.GetString(1), lettore.GetString(2), lettore.GetString(3), lettore.GetString(4)));
            return righe;
        }

        // ------------------------------------------------------------------ strumenti

        private static string? Testo(SqliteDataReader lettore, int colonna) => lettore.IsDBNull(colonna) ? null : lettore.GetString(colonna);

        private static SqliteCommand Comando(SqliteConnection connessione, SqliteTransaction? transazione, string sql, params (string Nome, object? Valore)[] parametri)
        {
            var comando = connessione.CreateCommand();
            comando.Transaction = transazione;
            comando.CommandText = sql;
            foreach (var (nome, valore) in parametri) comando.Parameters.AddWithValue(nome, valore ?? DBNull.Value);
            return comando;
        }

        private static int Esegui(SqliteConnection connessione, SqliteTransaction? transazione, string sql, params (string Nome, object? Valore)[] parametri)
        {
            using var comando = Comando(connessione, transazione, sql, parametri);
            return comando.ExecuteNonQuery();
        }

        private static long Scalare(SqliteConnection connessione, SqliteTransaction? transazione, string sql, params (string Nome, object? Valore)[] parametri)
        {
            using var comando = Comando(connessione, transazione, sql, parametri);
            return Convert.ToInt64(comando.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }
}
