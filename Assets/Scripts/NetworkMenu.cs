using System;
using System.Collections;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

public class NetworkMenu : MonoBehaviour
{
    [SerializeField] private int maxPlayers = 4;   // including the host
    [SerializeField] private string mainMenuScene = "MainMenu";

    // true quando o jogador chegou aqui vindo do menu principal (MenuLaunch)
    private bool launchedFromMenu;
    private bool starting;

    private string ip = "127.0.0.1";
    private string joinCodeInput = "";
    private string currentJoinCode = "";
    private string status = "";
    private bool busy;

    // ---------- Arranque vindo do menu principal ----------
    private IEnumerator Start()
    {
        if (MenuLaunch.Mode == LaunchMode.None) yield break; // cena aberta diretamente: fica o menu de debug

        launchedFromMenu = true;
        starting = true;
        LaunchMode mode = MenuLaunch.Mode;
        string address = MenuLaunch.Address;
        MenuLaunch.Clear();

        yield return null; // espera um frame para o NetworkManager estar pronto

        var nm = NetworkManager.Singleton;
        if (nm == null)
        {
            status = "NetworkManager não encontrado nesta cena.";
            starting = false;
            yield break;
        }

        switch (mode)
        {
            case LaunchMode.HostOnline:
                HostRelay();
                break;
            case LaunchMode.JoinOnline:
                JoinRelay(address);
                break;
            case LaunchMode.HostLan:
                nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", 7777, "0.0.0.0");
                nm.StartHost();
                break;
            case LaunchMode.JoinLan:
                nm.GetComponent<UnityTransport>().SetConnectionData(address, 7777);
                nm.StartClient();
                break;
        }
        starting = false;
    }

    /// <summary>Desliga a rede e volta ao menu principal (podes chamá-lo também de um menu de pausa).</summary>
    public void BackToMenu()
    {
        MenuLaunch.Error = string.IsNullOrEmpty(status) ? "A ligação falhou." : status;

        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            nm.Shutdown();
            // O NetworkManager sobrevive a mudanças de cena; destruímos para a cena de jogo criar um novo limpo
            Destroy(nm.gameObject);
        }
        SceneManager.LoadScene(mainMenuScene);
    }

    // ---------- Unity Services login ----------
    private async Task<bool> SignInAsync()
    {
        try
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
                // Different profile per game copy, so two copies on the same PC
                // (or Multiplayer Play Mode) don't log in as the same player
                options.SetProfile("player" + UnityEngine.Random.Range(0, 100000));
                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();

            return true;
        }
        catch (Exception e)
        {
            status = "Login failed: " + e.Message;
            Debug.LogException(e);
            return false;
        }
    }

    // ---------- Relay host ----------
    private async void HostRelay()
    {
        busy = true;
        status = "Creating game...";
        try
        {
            if (!await SignInAsync()) return;

            // Reserve room on Unity's relay servers (maxPlayers - 1 = clients besides the host)
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers - 1);
            currentJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
            transport.SetRelayServerData(AllocationUtils.ToRelayServerData(allocation, "dtls"));

            NetworkManager.Singleton.StartHost();
            status = "";
        }
        catch (Exception e)
        {
            status = "Host failed: " + e.Message;
            Debug.LogException(e);
        }
        finally { busy = false; }
    }

    // ---------- Relay client ----------
    private async void JoinRelay(string code)
    {
        busy = true;
        status = "Joining...";
        try
        {
            if (!await SignInAsync()) return;

            JoinAllocation join = await RelayService.Instance.JoinAllocationAsync(code.Trim().ToUpper());

            var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
            transport.SetRelayServerData(AllocationUtils.ToRelayServerData(join, "dtls"));

            NetworkManager.Singleton.StartClient();
            status = "";
        }
        catch (Exception e)
        {
            status = "Join failed: " + e.Message;
            Debug.LogException(e);
        }
        finally { busy = false; }
    }

    // ---------- Menu ----------
    private void OnGUI()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        // In game: the host keeps seeing the code to share it
        if (nm.IsListening)
        {
            if (nm.IsHost && !string.IsNullOrEmpty(currentJoinCode))
            {
                GUILayout.BeginArea(new Rect(20, 20, 220, 60));
                GUILayout.Label("Join code: " + currentJoinCode);
                if (GUILayout.Button("Copy code")) GUIUtility.systemCopyBuffer = currentJoinCode;
                GUILayout.EndArea();
            }
            return;
        }

        // Vindo do menu principal: não mostra o menu de debug, só o estado da ligação
        if (launchedFromMenu)
        {
            GUILayout.BeginArea(new Rect(20, 20, 320, 140));
            if (busy || starting)
            {
                GUILayout.Label("A ligar...");
            }
            else
            {
                GUILayout.Label(string.IsNullOrEmpty(status) ? "A ligação falhou." : status);
                if (GUILayout.Button("Voltar ao menu")) BackToMenu();
            }
            GUILayout.EndArea();
            return;
        }

        GUILayout.BeginArea(new Rect(20, 20, 240, 260));
        GUI.enabled = !busy;

        GUILayout.Label("— Online (Relay) —");
        if (GUILayout.Button("Host online")) HostRelay();
        joinCodeInput = GUILayout.TextField(joinCodeInput);
        if (GUILayout.Button("Join with code")) JoinRelay(joinCodeInput);

        GUILayout.Space(10);
        GUILayout.Label("— Local network (IP) —");
        if (GUILayout.Button("Host LAN"))
        {
            nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", 7777, "0.0.0.0");
            nm.StartHost();
        }
        ip = GUILayout.TextField(ip);
        if (GUILayout.Button("Join LAN"))
        {
            nm.GetComponent<UnityTransport>().SetConnectionData(ip, 7777);
            nm.StartClient();
        }

        GUI.enabled = true;
        if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);
        GUILayout.EndArea();
    }
}