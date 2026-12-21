using System;
using System.IO;
using System.Linq;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Database;
using Xunit;

namespace PersonalAutomationTool.Tests.Core
{
    /// <summary>
    /// <see cref="RenamerLog.RimappaRadice"/>: dopo lo spostamento di LOG &amp; DUMP lo storico delle
    /// rinomine deve puntare alla nuova posizione, o "Annulla ultima rinomina" non troverebbe più nulla.
    /// Stesso schema reale di <c>renamer_log</c> usato da <see cref="RenamerLogTests"/>.
    /// </summary>
    public sealed class RenamerLogRimappaturaTests : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("RenamerLogRimappa_");
        private readonly string _dbPath;

        public RenamerLogRimappaturaTests()
        {
            _dbPath = Path.Combine(_root.FullName, "test.db");
            using var db = new DatabaseManager(_dbPath);
            db.ExecuteNonQuery(@"CREATE TABLE renamer_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                ts TEXT NOT NULL,
                file_sig TEXT,
                old_path TEXT NOT NULL,
                new_path TEXT NOT NULL,
                template TEXT NOT NULL,
                result TEXT NOT NULL)");
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { _root.Delete(recursive: true); } catch { /* best-effort cleanup */ }
        }

        [Theory]
        [InlineData(@"C:\U\Desktop\LOG & DUMP\ETR700 117\SR1 LOG", @"D:\Dati\LOG & DUMP\ETR700 117\SR1 LOG")]
        [InlineData(@"c:\u\desktop\log & dump\x.pdf", @"D:\Dati\LOG & DUMP\x.pdf")]
        [InlineData(@"C:\U\Desktop\LOG & DUMP", @"D:\Dati\LOG & DUMP")]
        [InlineData(@"C:\U\Desktop\LOG & DUMP 2\x", null)]
        [InlineData(@"C:\U\Desktop\altro\x", null)]
        public void RimappaPercorso_SoloSottoLaVecchiaRadice(string percorso, string? atteso) =>
            Assert.Equal(atteso, LogDumpPathManager.Rimappa(percorso, @"C:\U\Desktop\LOG & DUMP", @"D:\Dati\LOG & DUMP"));

        [Fact]
        public void RimappaRadice_AggiornaIPercorsiDelloStorico_ELasciaGliAltri()
        {
            string vecchia = @"C:\U\Desktop\LOG & DUMP";
            string nuova = @"D:\Dati\LOG & DUMP";
            RenamerLog.RecordBatch(RenameBatchKind.HomeTicket,
                [($@"{vecchia}\ETR700 117\SR1 LOG", $@"{vecchia}\ETR700 117\SR2 LOG"),
                 (@"C:\Altrove\a", @"C:\Altrove\b")],
                _dbPath);

            int aggiornate = RenamerLog.RimappaRadice(vecchia, nuova, _dbPath);

            Assert.Equal(1, aggiornate);
            var batch = RenamerLog.GetLastBatch([RenameBatchKind.HomeTicket], _dbPath);
            Assert.NotNull(batch);
            var operazioni = batch!.Operations.OrderBy(o => o.Id).ToList();
            Assert.Equal($@"{nuova}\ETR700 117\SR1 LOG", operazioni[0].OldPath);
            Assert.Equal($@"{nuova}\ETR700 117\SR2 LOG", operazioni[0].NewPath);
            Assert.Equal(@"C:\Altrove\a", operazioni[1].OldPath);
            Assert.Equal(@"C:\Altrove\b", operazioni[1].NewPath);
        }
    }
}
