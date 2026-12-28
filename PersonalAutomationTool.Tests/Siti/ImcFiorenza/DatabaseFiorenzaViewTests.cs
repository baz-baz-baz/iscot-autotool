using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza
{
    /// <summary>
    /// Sviluppo › Database di IMC Fiorenza, con i pulsanti veri della pagina: nessuna modifica scritta va persa aggiungendo o
    /// eliminando righe, cambiando tabella o quando un salvataggio non riesce.
    /// </summary>
    public sealed class DatabaseFiorenzaViewTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("PatTests_vistafiorenza_");
        private readonly DatabaseFiorenza _database;
        private readonly List<string> _anomalie = [];

        public DatabaseFiorenzaViewTests()
        {
            _database = new DatabaseFiorenza(_cartella.FullName);
            _database.Prepara();
        }

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private DatabaseFiorenzaView Nuova()
        {
            var vista = new DatabaseFiorenzaView();
            vista.Collega(new EditorTabelle(_database), (titolo, _) => _anomalie.Add(titolo));
            vista.Measure(new Size(1200, 800));
            vista.Arrange(new Rect(0, 0, 1200, 800));
            vista.UpdateLayout();
            return vista;
        }

        private static DataRowView Treno(DatabaseFiorenzaView vista, string tipo, long treno) =>
            vista.Griglia.Items.Cast<DataRowView>().Single(r => tipo.Equals(r["tipo"]) && treno.Equals(r["treno"]));

        private static void Premi(Button pulsante) => pulsante.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        private object? NelFile(string sql)
        {
            using var connessione = _database.ApriConnessione();
            using var comando = connessione.CreateCommand();
            comando.CommandText = sql;
            return comando.ExecuteScalar();
        }

        [Fact]
        public void Apertura_ITreniConLeColonneDelDatabase()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();

                Assert.Equal(["flotte", "indirizzi_email"], vista.CmbTabelle.Items.Cast<string>());
                Assert.Equal("flotte", vista.CmbTabelle.SelectedItem);
                Assert.Equal(130, vista.Griglia.Items.Count);
                Assert.Equal(["id", "tipo", "treno", "software", "note"], vista.Griglia.Columns.Select(c => c.Header));
                Assert.Equal([true, false, false, false, false], vista.Griglia.Columns.Select(c => c.IsReadOnly));
                Assert.Equal($"File aperto: {_database.Percorso}", vista.TxtPercorsoFile.Text);
                Assert.Equal(Visibility.Collapsed, vista.TxtEsito.Visibility);
                Assert.False(vista.HaModifichePendenti());
            });
        }

        [Fact]
        public void Salva_ERicarica()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                int cambiati = 0;
                vista.DatiCambiati += () => cambiati++;

                Treno(vista, "ETR421", 18)["software"] = "ELO_ERTMS_BL3_02.02.B06 CR2";
                Assert.True(vista.HaModifichePendenti());
                Premi(vista.BtnSalva);
                Assert.Equal("Salvata 1 riga.", vista.TxtEsito.Text);
                Assert.False(vista.HaModifichePendenti());
                Assert.Equal(1, cambiati);
                Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", NelFile("SELECT software FROM flotte WHERE tipo = 'ETR421' AND treno = 18;"));

                Premi(vista.BtnSalva);
                Assert.Equal("Nessuna modifica da salvare.", vista.TxtEsito.Text);

                Treno(vista, "ETR421", 18)["software"] = "sbagliato";
                Premi(vista.BtnRicarica);
                Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", Treno(vista, "ETR421", 18)["software"]);
                Assert.Equal(1, cambiati);
            });
        }

        /// <summary>Da SharePoint arriva un software mentre si scrive una nota: salvando restano tutti e due, e la griglia li mostra.</summary>
        [Fact]
        public void SalvaDopoSharePoint_LaVersioneNuovaResta_ESiVede()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                const string nuovo = "ELO_ERTMS_BL3_02.02.B06 CR2";
                var vista = Nuova();
                vista.Griglia.SelectedItem = Treno(vista, "ETR421", 18);
                Treno(vista, "ETR421", 18)["note"] = "vista in officina";
                NelFile($"UPDATE flotte SET software = '{nuovo}' WHERE tipo = 'ETR421' AND treno = 18;");
                vista.AggiornataDaSharePoint("flotte");

                Premi(vista.BtnSalva);

                Assert.Equal("Salvata 1 riga.", vista.TxtEsito.Text);
                Assert.Equal(nuovo, NelFile("SELECT software FROM flotte WHERE tipo = 'ETR421' AND treno = 18;"));
                var riga = Assert.IsType<DataRowView>(vista.Griglia.SelectedItem);
                Assert.Equal((18L, nuovo, "vista in officina"), (riga["treno"], riga["software"], riga["note"]));
            });
        }

        [Fact]
        public void NuovaRigaEdElimina_NonPerdonoLeModificheInCorso()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                Treno(vista, "ETR421", 18)["software"] = "ELO_ERTMS_BL3_02.02.B06 CR2";

                Premi(vista.BtnNuovaRiga);
                Assert.Equal(131, vista.Griglia.Items.Count);
                var nuova = Assert.IsType<DataRowView>(vista.Griglia.SelectedItem);
                Assert.Equal("Nuovo", nuova["tipo"]);
                Assert.Equal("ELO_ERTMS_BL3_02.02.B06 CR2", NelFile("SELECT software FROM flotte WHERE tipo = 'ETR421' AND treno = 18;"));

                // La riga da eliminare può essere rimasta a metà: le sue modifiche non impediscono di toglierla.
                nuova["tipo"] = DBNull.Value;
                Treno(vista, "ETR421", 23)["note"] = "vista in officina";
                vista.Griglia.SelectedItem = nuova;
                Premi(vista.BtnEliminaRiga);
                Assert.Equal("Riga eliminata.", vista.TxtEsito.Text);
                Assert.Equal(130, vista.Griglia.Items.Count);
                Assert.Equal("vista in officina", NelFile("SELECT note FROM flotte WHERE tipo = 'ETR421' AND treno = 23;"));

                vista.Griglia.SelectedItem = null;
                Premi(vista.BtnEliminaRiga);
                Assert.Equal("Seleziona la riga da eliminare.", vista.TxtEsito.Text);
            });
        }

        [Theory]
        [InlineData("treno", 19L, "Modifiche non salvate: esiste già una riga con lo stesso tipo e lo stesso treno.")]
        [InlineData("tipo", "", "Modifiche non salvate: tipo e treno non possono restare vuoti.")]
        [InlineData("tipo", "ETR700", "Modifiche non salvate: riga «ETR700 18», «ETR700» non è una flotta di IMC Fiorenza (sono ETR421, ETR521-S1, ETR521).")]
        [InlineData("software", "STB 08.00.0015", "Modifiche non salvate: riga «ETR421 18», software STB su un ETR421.")]
        [InlineData("treno", 0L, "Modifiche non salvate: riga «ETR421 0», il treno «0» non è un numero valido.")]
        public void ValoreRifiutato_LoSpiegaENonPerdeNulla(string colonna, object valore, string messaggio)
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                Treno(vista, "ETR421", 18)[colonna] = valore;

                vista.CmbTabelle.SelectedItem = "indirizzi_email"; // cambiare tabella salva prima: non riesce, si resta qui
                Assert.Equal(messaggio, vista.TxtEsito.Text);
                Assert.Equal("flotte", vista.CmbTabelle.SelectedItem);
                Assert.Equal(130, vista.Griglia.Items.Count);
                Assert.True(vista.HaModifichePendenti());

                Premi(vista.BtnNuovaRiga);
                Assert.Equal(messaggio, vista.TxtEsito.Text);
                Assert.Equal(130L, NelFile("SELECT COUNT(*) FROM flotte;"));
                Assert.Empty(_anomalie); // un valore da correggere non è un'anomalia
            });
        }

        [Fact]
        public void CambioTabella_SalvaEApreLaRubrica()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                Treno(vista, "ETR521", 24)["note"] = "ok";

                vista.CmbTabelle.SelectedItem = "indirizzi_email";

                Assert.Empty(vista.Griglia.Items);
                Assert.Equal(["id", "nome", "email", "categoria"], vista.Griglia.Columns.Select(c => c.Header));
                Assert.Equal("ok", NelFile("SELECT note FROM flotte WHERE tipo = 'ETR521' AND treno = 24;"));
            });
        }

        [Fact]
        public void Rotella_SulMenu_LaTabellaResta()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                var rotella = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                vista.CmbTabelle.RaiseEvent(rotella);
                Assert.Equal((true, "flotte"), (rotella.Handled, vista.CmbTabelle.SelectedItem)); // non gestita, col fuoco sul menu aprirebbe la rubrica
            });
        }

        [Fact]
        public void FileSparito_LoDiceELoRegistra()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var vista = Nuova();
                Treno(vista, "ETR421", 18)["software"] = "ELO_ERTMS_BL3_02.02.B06 CR2";
                File.Delete(_database.Percorso);

                Premi(vista.BtnSalva);

                Assert.StartsWith("Modifiche non salvate: ", vista.TxtEsito.Text);
                Assert.True(vista.HaModifichePendenti());
                Assert.Single(_anomalie);
            });
        }
    }
}
