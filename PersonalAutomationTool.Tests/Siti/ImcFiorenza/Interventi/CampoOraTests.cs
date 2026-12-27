using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcFiorenza.Pagine;
using Xunit;

namespace PersonalAutomationTool.Tests.Siti.ImcFiorenza.Interventi
{
    /// <summary>L'orario «HH:MM»: che cosa resta scritto a ogni tasto, e quando il valore passa ai dati.</summary>
    public sealed class CampoOraTests
    {
        /// <summary>Le cifre una dopo l'altra, da vuoto: la maschera non lascia mai scrivere un'ora che non esiste.</summary>
        [Theory]
        [InlineData("0830", "08:30")]
        [InlineData("2359", "23:59")]
        [InlineData("830", "08:30")] // «8» non comincia nessuna ora a due cifre: è 08
        [InlineData("97", "09:07")]
        [InlineData("25", "2_:__")] // le 25 non esistono: il 5 non si scrive
        [InlineData("2530", "23:0_")]
        [InlineData("1275", "12:07")]
        [InlineData("123456", "12:34")]
        [InlineData("1", "1_:__")]
        public void Cifre(string tasti, string attesa)
        {
            var (testo, cursore) = (MascheraOra.Vuota, 0);
            foreach (char c in tasti) (testo, cursore) = MascheraOra.Cifra(testo, cursore, c);
            Assert.Equal(attesa, testo);
        }

        [Fact]
        public void Cifra_SopraUnOrarioScritto()
        {
            Assert.Equal(("12:30", 1), MascheraOra.Cifra("02:30", 0, '1'));
            Assert.Equal(("2_:30", 1), MascheraOra.Cifra("18:30", 0, '2')); // 28 non esiste: l'altra cifra si riscrive
            Assert.Equal(("08:45", 4), MascheraOra.Cifra("08:35", 2, '4')); // sui due punti si è già ai minuti
        }

        [Theory]
        [InlineData("1_:__", "01:00")]
        [InlineData("2_:30", "02:30")]
        [InlineData("08:__", "08:00")]
        [InlineData("12:3_", "12:30")]
        [InlineData("12:_5", "12:05")]
        [InlineData("__:30", "__:__")]
        [InlineData("__:__", "__:__")]
        [InlineData("08:27", "08:27")]
        public void Lasciandolo_SiCompleta(string scritto, string attesa) => Assert.Equal(attesa, MascheraOra.Completa(scritto));

        [Theory]
        [InlineData("1:15", "01:15")]
        [InlineData("8.30", "08:30")]
        [InlineData("0830", "08:30")]
        [InlineData("830", "08:30")]
        [InlineData("8", "08:00")]
        [InlineData("", "__:__")]
        [InlineData("24:00", null)]
        [InlineData("boh", null)]
        public void DaUnTesto(string testo, string? attesa) => Assert.Equal(attesa, MascheraOra.Di(testo));

        [Theory]
        [InlineData("23:30", false, 1, "00:30")]
        [InlineData("00:30", false, -1, "23:30")]
        [InlineData("08:59", true, 1, "08:00")]
        [InlineData("08:00", true, -1, "08:59")]
        [InlineData("__:__", false, 1, "00:00")]
        public void Frecce(string da, bool minuti, int passo, string attesa) => Assert.Equal(attesa, MascheraOra.Sposta(da, minuti, passo));

        private sealed class Dati
        {
            public string Valore { get; set; } = string.Empty;
        }

        private static CampoOra Campo(Dati dati)
        {
            var campo = new CampoOra { DataContext = dati };
            campo.SetBinding(CampoOra.OraProperty, new Binding(nameof(Dati.Valore)));
            campo.Measure(new Size(200, 60));
            campo.Arrange(new Rect(0, 0, 200, 60));
            campo.UpdateLayout();
            return campo;
        }

        private static void Scrivi(CampoOra campo, string tasti)
        {
            foreach (char c in tasti)
                campo.Casella.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, campo.Casella, c.ToString())) { RoutedEvent = UIElement.PreviewTextInputEvent });
        }

        private static void Lascia(CampoOra campo) => campo.Casella.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, campo.Casella, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });

        /// <summary>I dati non vedono mai un orario a metà: cambiano quando è intero, quando si lascia il campo o quando si svuota.</summary>
        [Fact]
        public void PassaSoloOrariInteri() => AmbienteWpfTest.Esegui(() =>
        {
            var dati = new Dati { Valore = "1:15" };
            var campo = Campo(dati);
            Assert.Equal("01:15", campo.Casella.Text);
            Lascia(campo);
            Assert.Equal("1:15", dati.Valore); // non toccato, resta com'era scritto

            campo.Casella.SelectAll();
            Scrivi(campo, "22");
            Assert.Equal(("22:__", "1:15"), (campo.Casella.Text, dati.Valore));
            Scrivi(campo, "3x0");
            Assert.Equal(("22:30", "22:30"), (campo.Casella.Text, dati.Valore));

            campo.Casella.SelectAll();
            Scrivi(campo, "9:");
            Lascia(campo);
            Assert.Equal(("09:00", "09:00"), (campo.Casella.Text, dati.Valore));

            campo.Casella.SelectAll();
            Scrivi(campo, "1:05"); // «1:» sono le ore
            Assert.Equal("01:05", dati.Valore);

            campo.BtnGiu.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("01:04", dati.Valore); // il cursore era nei minuti
            campo.Casella.Select(0, 0);
            campo.BtnSu.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(("02:04", "02"), (dati.Valore, campo.Casella.SelectedText));

            campo.Casella.SelectAll();
            ApplicationCommands.Cut.Execute(null, campo.Casella);
            Assert.Equal((MascheraOra.Vuota, ""), (campo.Casella.Text, dati.Valore));
        });

        [Fact]
        public void SolaLettura_NonSiScrive_EUnTestoDiPrimaSiVede() => AmbienteWpfTest.Esegui(() =>
        {
            var dati = new Dati { Valore = "02:45" };
            var campo = Campo(dati);
            campo.Modificabile = false;
            campo.UpdateLayout();
            Assert.Equal((true, Visibility.Collapsed), (campo.Casella.IsReadOnly, campo.Frecce.Visibility));
            campo.Casella.SelectAll();
            Scrivi(campo, "0100");
            Lascia(campo);
            Assert.Equal("02:45", dati.Valore);

            dati = new Dati { Valore = "verso sera" };
            campo = Campo(dati);
            Lascia(campo);
            Assert.Equal(("verso sera", "verso sera"), (campo.Casella.Text, dati.Valore));
            campo.Casella.SelectAll();
            Scrivi(campo, "1800");
            Assert.Equal("18:00", dati.Valore);
        });
    }
}
