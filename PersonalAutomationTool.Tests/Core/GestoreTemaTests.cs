using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using Xunit;
using PersonalAutomationTool.Shell.Preferenze;
using PersonalAutomationTool.Shell.Stili;

namespace PersonalAutomationTool.Tests.Core
{
    public sealed class GestoreTemaTests : IDisposable
    {
        private readonly DirectoryInfo _cartella = Directory.CreateTempSubdirectory("GestoreTema_");

        private string File_ => Path.Combine(_cartella.FullName, "dati", GlobalPrefsStore.NomeFile);

        public void Dispose()
        {
            try { _cartella.Delete(recursive: true); } catch (IOException) { }
        }

        [Fact]
        public void SenzaFile_TemaChiaro()
        {
            Assert.False(new GestoreTema(new GlobalPrefsStore(() => File_)).LeggiPreferenza());
        }

        [Fact]
        public void LaPreferenza_SiRicorda()
        {
            var tema = new GestoreTema(new GlobalPrefsStore(() => File_));

            tema.SalvaPreferenza(true);
            Assert.True(new GestoreTema(new GlobalPrefsStore(() => File_)).LeggiPreferenza());

            tema.SalvaPreferenza(false);
            Assert.False(new GestoreTema(new GlobalPrefsStore(() => File_)).LeggiPreferenza());
        }

        [Theory]
        [InlineData("non è json")]
        [InlineData("{\"scuro\": \"sì\"}")]
        [InlineData("[]")]
        public void FileRovinato_TemaChiaro(string contenuto)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, contenuto);

            Assert.False(new GestoreTema(new GlobalPrefsStore(() => File_)).LeggiPreferenza());
        }

        [Fact]
        public void Applica_AggiungeIlDizionarioScuroUnaVolta_ELoToglie()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var risorse = new ResourceDictionary();

                GestoreTema.Applica(risorse, scuro: true);
                GestoreTema.Applica(risorse, scuro: true);
                Assert.Single(risorse.MergedDictionaries, d => d.Source == GestoreTema.SorgenteScuro);
                Assert.Equal(Color.FromRgb(0x0C, 0x12, 0x1B), ((SolidColorBrush)risorse["BrushSfondo"]).Color);

                GestoreTema.Applica(risorse, scuro: false);
                Assert.Empty(risorse.MergedDictionaries);
                Assert.False(risorse.Contains("BrushSfondo"));
            });
        }

        /// <summary>Una chiave del tema scuro che non c'è nel chiaro sarebbe un refuso: nessuna vista la userebbe.</summary>
        [Fact]
        public void IlTemaScuro_RidefinisceSoloColoriDelTemaChiaro()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var chiaro = new ResourceDictionary { Source = new Uri("pack://application:,,,/PersonalAutomationTool.Shell;component/Stili/Tema.xaml") };
                var scuro = new ResourceDictionary { Source = GestoreTema.SorgenteScuro };

                Assert.NotEmpty(scuro.Keys);
                foreach (object chiave in scuro.Keys)
                {
                    Assert.True(chiave is string, $"chiave non testuale: {chiave}");
                    Assert.True(chiaro.Contains(chiave), $"{chiave} non esiste in Tema.xaml");
                    Assert.IsType<SolidColorBrush>(scuro[chiave]);
                    Assert.IsType<SolidColorBrush>(chiaro[chiave]);
                }
                // I colori di fondo, testo e bordi cambiano tutti: sono quelli che fanno il tema.
                foreach (string chiave in new[] { "BrushSfondo", "BrushSuperficie", "BrushSuperficie2", "BrushSuperficie3", "BrushBordo", "BrushTesto", "BrushTesto2", "BrushTesto3", "BrushVelo" })
                    Assert.Contains(chiave, scuro.Keys.Cast<string>());
            });
        }

        [Fact]
        public void Imposta_CambiaIColoriDellApplicazione_ELIconaDelPulsante()
        {
            AmbienteWpfTest.Esegui(() =>
            {
                var tema = new GestoreTema(new GlobalPrefsStore(() => File_));
                try
                {
                    tema.Imposta(true, salva: true);

                    Assert.True(tema.Scuro);
                    Assert.Equal("\uE706", tema.Icona);
                    Assert.Equal(Color.FromRgb(0xE6, 0xEC, 0xF4), ((SolidColorBrush)Application.Current.FindResource("BrushTesto")).Color);
                    Assert.True(tema.LeggiPreferenza());

                    tema.AlternaCommand.Execute(null);

                    Assert.False(tema.Scuro);
                    Assert.Equal("\uE708", tema.Icona);
                    Assert.Equal(Color.FromRgb(0x0F, 0x17, 0x2A), ((SolidColorBrush)Application.Current.FindResource("BrushTesto")).Color);
                    Assert.False(tema.LeggiPreferenza());
                }
                finally
                {
                    tema.Imposta(false, salva: false);
                }
            });
        }
    }
}
