/// <summary>O que o jogador escolheu no menu principal.</summary>
public enum LaunchMode
{
    None,        // a cena de jogo foi aberta diretamente (editor): usa o menu de debug
    HostOnline,  // Relay
    JoinOnline,  // Relay, Address = código
    HostLan,
    JoinLan      // Address = IP
}

/// <summary>
/// Ponte entre o menu principal e a cena de jogo.
/// O MainMenu escreve aqui e carrega a cena de jogo; o NetworkMenu (que vive na cena de jogo, junto ao
/// NetworkManager) lê isto no Start e arranca o host/cliente.
/// </summary>
public static class MenuLaunch
{
    public static LaunchMode Mode = LaunchMode.None;
    public static string Address = "";

    /// <summary>Mensagem de erro a mostrar no menu quando se volta da cena de jogo.</summary>
    public static string Error = "";

    public static void Clear()
    {
        Mode = LaunchMode.None;
        Address = "";
    }
}
