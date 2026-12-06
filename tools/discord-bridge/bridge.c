#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define PIPE_NAME L"\\\\.\\pipe\\discord-ipc-0"
#define BUFFER 65536

static unsigned short g_port;
static char g_key[128];
static volatile LONG g_clients;
static volatile LONG g_everConnected;
static volatile LONGLONG g_lastActive;

typedef struct { HANDLE pipe; SOCKET sock; } Link;

static LONGLONG now(void) { return (LONGLONG)GetTickCount64(); }

static BOOL finish(HANDLE pipe, OVERLAPPED *ov, BOOL started, DWORD *done)
{
    if (!started && GetLastError() != ERROR_IO_PENDING) return FALSE;
    return GetOverlappedResult(pipe, ov, done, TRUE);
}

static DWORD WINAPI pipe_to_socket(LPVOID arg)
{
    Link *link = arg;
    char *buf = malloc(BUFFER);
    OVERLAPPED ov = {0};
    ov.hEvent = CreateEventW(NULL, TRUE, FALSE, NULL);
    for (;;)
    {
        DWORD got = 0;
        ResetEvent(ov.hEvent);
        if (!finish(link->pipe, &ov, ReadFile(link->pipe, buf, BUFFER, NULL, &ov), &got) || got == 0) break;
        for (DWORD off = 0; off < got;)
        {
            int sent = send(link->sock, buf + off, (int)(got - off), 0);
            if (sent <= 0) goto done;
            off += (DWORD)sent;
        }
        g_lastActive = now();
    }
done:
    shutdown(link->sock, SD_BOTH);
    CloseHandle(ov.hEvent);
    free(buf);
    return 0;
}

static SOCKET connect_discord(void)
{
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s == INVALID_SOCKET) return INVALID_SOCKET;
    struct sockaddr_in addr = {0};
    addr.sin_family = AF_INET;
    addr.sin_port = htons(g_port);
    addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    int len = (int)strlen(g_key);
    if (connect(s, (struct sockaddr *)&addr, sizeof(addr)) != 0 || send(s, g_key, len, 0) != len || send(s, "\n", 1, 0) != 1)
    {
        closesocket(s);
        return INVALID_SOCKET;
    }
    return s;
}

static DWORD WINAPI serve_client(LPVOID arg)
{
    HANDLE pipe = arg;
    Link link = { pipe, connect_discord() };
    if (link.sock == INVALID_SOCKET)
    {
        fprintf(stderr, "snow-discord-bridge: can't reach Snow on port %u\n", g_port);
    }
    else
    {
        HANDLE other = CreateThread(NULL, 0, pipe_to_socket, &link, 0, NULL);
        char *buf = malloc(BUFFER);
        OVERLAPPED ov = {0};
        ov.hEvent = CreateEventW(NULL, TRUE, FALSE, NULL);
        for (;;)
        {
            int got = recv(link.sock, buf, BUFFER, 0);
            if (got <= 0) break;
            DWORD wrote = 0;
            ResetEvent(ov.hEvent);
            if (!finish(pipe, &ov, WriteFile(pipe, buf, (DWORD)got, NULL, &ov), &wrote)) break;
            g_lastActive = now();
        }
        CancelIoEx(pipe, NULL);
        if (other) { WaitForSingleObject(other, 5000); CloseHandle(other); }
        closesocket(link.sock);
        CloseHandle(ov.hEvent);
        free(buf);
    }
    DisconnectNamedPipe(pipe);
    CloseHandle(pipe);
    g_lastActive = now();
    InterlockedDecrement(&g_clients);
    return 0;
}

int main(int argc, char **argv)
{
    if (argc < 3 || atoi(argv[1]) <= 0 || atoi(argv[1]) > 65535)
    {
        fprintf(stderr, "usage: snow-discord-bridge.exe <port> <key>\n");
        return 2;
    }
    g_port = (unsigned short)atoi(argv[1]);
    strncpy(g_key, argv[2], sizeof(g_key) - 1);

    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return 1;

    BOOL first = TRUE;
    g_lastActive = now();
    for (;;)
    {
        HANDLE pipe = CreateNamedPipeW(PIPE_NAME,
            PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | (first ? FILE_FLAG_FIRST_PIPE_INSTANCE : 0),
            PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT, PIPE_UNLIMITED_INSTANCES, BUFFER, BUFFER, 0, NULL);
        if (pipe == INVALID_HANDLE_VALUE)
        {
            if (first) return 0;
            Sleep(1000);
            continue;
        }
        first = FALSE;

        OVERLAPPED ov = {0};
        ov.hEvent = CreateEventW(NULL, TRUE, FALSE, NULL);
        BOOL connected = ConnectNamedPipe(pipe, &ov) || GetLastError() == ERROR_PIPE_CONNECTED;
        while (!connected)
        {
            if (WaitForSingleObject(ov.hEvent, 1000) == WAIT_OBJECT_0)
            {
                DWORD unused;
                connected = GetOverlappedResult(pipe, &ov, &unused, FALSE);
                if (!connected) break;
                continue;
            }
            LONGLONG idleLimit = g_everConnected ? 120000 : 300000;
            if (g_clients == 0 && now() - g_lastActive > idleLimit)
            {
                CancelIoEx(pipe, &ov);
                CloseHandle(ov.hEvent);
                CloseHandle(pipe);
                WSACleanup();
                return 0;
            }
        }
        CloseHandle(ov.hEvent);
        if (!connected) { CloseHandle(pipe); continue; }

        InterlockedIncrement(&g_clients);
        g_everConnected = 1;
        HANDLE t = CreateThread(NULL, 0, serve_client, pipe, 0, NULL);
        if (t) CloseHandle(t);
        else { InterlockedDecrement(&g_clients); DisconnectNamedPipe(pipe); CloseHandle(pipe); }
    }
}
