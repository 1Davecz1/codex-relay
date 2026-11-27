using System.Text.RegularExpressions;

namespace RelayClient.Services;

// Min mezer = min tokenu: 3+ prazdnych radku scvrkneme na jeden prazdny a orizneme okraje.
internal static class TextMinifier
{
    public static string Minify(string text) => Regex.Replace(text.Replace("\r\n", "\n"), @"\n{3,}", "\n\n").Trim();

    // Rychly odhad pred odeslanim (cca 4 znaky = 1 token). Presna cisla vrati az server.
    public static int EstimateTokens(string text) => text.Length / 4;
}
