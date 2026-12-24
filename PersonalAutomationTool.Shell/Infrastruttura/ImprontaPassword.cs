using System;
using System.Globalization;
using System.Security.Cryptography;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Una password tenuta come impronta (PBKDF2 con sale), non in chiaro: nel codice e nell'eseguibile si legge solo quella. Non rende forte una
    /// password debole: chi ha l'impronta può provarne tante, e una corta la trova comunque.
    /// </summary>
    public static class ImprontaPassword
    {
        private const int Iterazioni = 210_000;
        private const int Lunghezza = 32;

        /// <summary>L'impronta da scrivere al posto di <paramref name="password"/>: <c>iterazioni.sale.impronta</c>. Diversa a ogni chiamata.</summary>
        public static string Crea(string password)
        {
            ArgumentException.ThrowIfNullOrEmpty(password);
            byte[] sale = RandomNumberGenerator.GetBytes(16);
            return $"{Iterazioni.ToString(CultureInfo.InvariantCulture)}.{Convert.ToBase64String(sale)}.{Convert.ToBase64String(Deriva(password, sale, Iterazioni))}";
        }

        /// <summary>Vero solo se <paramref name="inserita"/> è esattamente la password di <paramref name="impronta"/>. Dura qualche decina di millisecondi.</summary>
        public static bool Verifica(string? inserita, string impronta)
        {
            ArgumentNullException.ThrowIfNull(impronta);
            if (string.IsNullOrEmpty(inserita)) return false;
            if (impronta.Split('.') is not [var iterazioni, var sale, var attesa]) throw new FormatException("L'impronta della password non è scritta come iterazioni.sale.impronta.");
            return CryptographicOperations.FixedTimeEquals(
                Deriva(inserita, Convert.FromBase64String(sale), int.Parse(iterazioni, CultureInfo.InvariantCulture)), Convert.FromBase64String(attesa));
        }

        private static byte[] Deriva(string password, byte[] sale, int iterazioni) =>
            Rfc2898DeriveBytes.Pbkdf2(password, sale, iterazioni, HashAlgorithmName.SHA256, Lunghezza);
    }
}
