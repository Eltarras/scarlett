using System.Globalization;

namespace ScarlettSetup
{
    internal static class InstallerText
    {
        private static readonly System.Collections.Generic.Dictionary<string, string> Portuguese = new()
        {
            ["Scarlett Setup"] = "Instalação do Scarlett",
            ["Setup"] = "Instalação",
            ["Welcome"] = "Boas-vindas",
            ["Check your PC"] = "Verificar seu PC",
            ["Install"] = "Instalar",
            ["Ready"] = "Concluído",
            ["Install Scarlett"] = "Instalar o Scarlett",
            ["License"] = "Licença",
            ["Takes about a minute"] = "Leva cerca de um minuto",
            ["WELCOME"] = "BOAS-VINDAS",
            ["A console home screen for your handheld"] = "Uma tela inicial de console para seu portátil",
            ["Scarlett replaces the home screen of Xbox mode with one launcher for every game you own, made for a controller from the moment you turn your device on."] = "O Scarlett substitui a tela inicial do modo Xbox por um único launcher para todos os seus jogos, pronto para usar com o controle desde que você liga o dispositivo.",
            ["One library"] = "Biblioteca única",
            ["Steam, Epic, Xbox and Game Pass games together."] = "Jogos da Steam, Epic, Xbox e Game Pass em um só lugar.",
            ["Quick Resume"] = "Retomada rápida",
            ["Suspend games and pick up right where you left off."] = "Suspenda os jogos e continue exatamente de onde parou.",
            ["Command Center"] = "Central de comandos",
            ["Power, display and overlay controls in Game Bar."] = "Controles de energia, tela e sobreposição na Game Bar.",
            ["STEP 2 OF 4"] = "ETAPA 2 DE 4",
            ["Checking your PC"] = "Verificando seu PC",
            ["Scarlett needs a few things from Windows."] = "O Scarlett precisa de alguns recursos do Windows.",
            ["Back"] = "Voltar",
            ["Everything Scarlett needs is here"] = "Tudo de que o Scarlett precisa está disponível",
            ["Scarlett can’t be installed on this version of Windows"] = "O Scarlett não pode ser instalado nesta versão do Windows",
            ["STEP 3 OF 4"] = "ETAPA 3 DE 4",
            ["Installing Scarlett"] = "Instalando o Scarlett",
            ["Try again"] = "Tentar novamente",
            ["Open the log"] = "Abrir o registro",
            ["All done"] = "Tudo pronto",
            ["Scarlett couldn’t be installed"] = "Não foi possível instalar o Scarlett",
            ["Something went wrong: "] = "Ocorreu um erro: ",
            ["The log shows which steps finished."] = "O registro mostra quais etapas foram concluídas.",
            ["Scarlett is up to date"] = "O Scarlett está atualizado",
            ["You’re all set"] = "Tudo pronto!",
            ["Scarlett is your Xbox mode home screen. On first launch it asks a few quick questions about your device and how you like to play."] = "O Scarlett é a tela inicial do seu modo Xbox. Na primeira execução, ele fará algumas perguntas rápidas sobre seu dispositivo e suas preferências de jogo.",
            ["Scarlett is installed. Open it from the Start menu."] = "O Scarlett foi instalado. Abra-o pelo menu Iniciar.",
            ["Open Scarlett"] = "Abrir o Scarlett",
            ["One last step: in Xbox mode settings, set Choose home app to Scarlett. Then press the Xbox button, or restart, to land in Scarlett."] = "Falta só uma etapa: nas configurações do modo Xbox, escolha Scarlett como aplicativo inicial. Depois, pressione o botão Xbox ou reinicie o dispositivo para abrir o Scarlett.",
            ["Choose Scarlett as home app"] = "Definir Scarlett como aplicativo inicial",
            ["Opening Scarlett…"] = "Abrindo o Scarlett…",
            ["Scarlett is taking longer than usual to open. Try again, or open it from the Start menu."] = "O Scarlett está demorando mais que o normal para abrir. Tente novamente ou abra-o pelo menu Iniciar.",
            ["Pin Scarlett Command Center in Game Bar"] = "Fixe a Central de comandos do Scarlett na Game Bar",
            ["Press the Xbox button, open the widget menu and pin Scarlett Command Center for power modes, resolution, overlay and FSR in any game."] = "Pressione o botão Xbox, abra o menu de widgets e fixe a Central de comandos do Scarlett para acessar modos de energia, resolução, sobreposição e FSR em qualquer jogo.",
            ["Close"] = "Fechar",
            ["Version "] = "Versão ",
            ["Free and open source (MIT)"] = "Gratuito e de código aberto (MIT)",
            ["Developer Mode"] = "Modo de Desenvolvedor",
            ["On"] = "Ativado",
            ["Found"] = "Encontrado",
            ["Not found on this PC. Scarlett still installs and works as a launcher from the desktop."] = "Não encontrado neste PC. O Scarlett ainda será instalado e funcionará como launcher na área de trabalho.",
            ["Scarlett’s signing certificate"] = "Certificado de assinatura do Scarlett",
            ["Trusted during install, so Windows can verify Scarlett’s packages"] = "Confiável durante a instalação para que o Windows possa verificar os pacotes do Scarlett",
        };

        internal static bool IsBrazilianPortuguese => CultureInfo.CurrentUICulture.Name.StartsWith("pt-BR", true, CultureInfo.InvariantCulture);
        internal static string Get(string text) => IsBrazilianPortuguese && Portuguese.TryGetValue(text, out var translated) ? translated : text;
    }
}
