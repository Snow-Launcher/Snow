#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define BUFFER 4096
#define GIVE_UP_MS (15 * 60 * 1000)
#define SNOW_CHECK_MS 5000

static int snow_listening(unsigned short port)
{
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s == INVALID_SOCKET) return 1;
    struct sockaddr_in addr = {0};
    addr.sin_family = AF_INET;
    addr.sin_port = htons(port);
    addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    int listening = connect(s, (struct sockaddr *)&addr, sizeof(addr)) == 0;
    closesocket(s);
    return listening;
}

static HANDLE open_pipe(const wchar_t *path, unsigned short port)
{
    ULONGLONG start = GetTickCount64();
    ULONGLONG checked = start;
    while (GetTickCount64() - start < GIVE_UP_MS)
    {
        HANDLE pipe = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, 0, NULL, OPEN_EXISTING, 0, NULL);
        if (pipe != INVALID_HANDLE_VALUE) return pipe;
        if (GetLastError() == ERROR_PIPE_BUSY) WaitNamedPipeW(path, 1000);
        else Sleep(300);
        if (GetTickCount64() - checked >= SNOW_CHECK_MS)
        {
            checked = GetTickCount64();
            if (!snow_listening(port)) break;
        }
    }
    return INVALID_HANDLE_VALUE;
}

static SOCKET connect_snow(unsigned short port, const char *key)
{
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s == INVALID_SOCKET) return INVALID_SOCKET;
    struct sockaddr_in addr = {0};
    addr.sin_family = AF_INET;
    addr.sin_port = htons(port);
    addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    int len = (int)strlen(key);
    if (connect(s, (struct sockaddr *)&addr, sizeof(addr)) != 0 || send(s, key, len, 0) != len || send(s, "\n", 1, 0) != 1)
    {
        closesocket(s);
        return INVALID_SOCKET;
    }
    return s;
}

int main(int argc, char **argv)
{
    if (argc < 4 || atoi(argv[2]) <= 0 || atoi(argv[2]) > 65535 || strlen(argv[1]) > 200)
    {
        fprintf(stderr, "usage: snow-state-pipe-relay.exe <pipe name> <port> <key>\n");
        return 2;
    }
    wchar_t path[256];
    swprintf(path, 256, L"\\\\.\\pipe\\%hs", argv[1]);

    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0) return 1;

    HANDLE pipe = open_pipe(path, (unsigned short)atoi(argv[2]));
    if (pipe == INVALID_HANDLE_VALUE) { WSACleanup(); return 0; }

    SOCKET sock = connect_snow((unsigned short)atoi(argv[2]), argv[3]);
    if (sock == INVALID_SOCKET)
    {
        fprintf(stderr, "snow-state-pipe-relay: can't reach Snow on port %s\n", argv[2]);
        CloseHandle(pipe);
        WSACleanup();
        return 1;
    }

    char buf[BUFFER];
    for (;;)
    {
        DWORD got = 0;
        if (!ReadFile(pipe, buf, BUFFER, &got, NULL) && GetLastError() != ERROR_MORE_DATA) break;
        if (got == 0) continue;
        for (DWORD off = 0; off < got;)
        {
            int sent = send(sock, buf + off, (int)(got - off), 0);
            if (sent <= 0) goto done;
            off += (DWORD)sent;
        }
    }
done:
    closesocket(sock);
    CloseHandle(pipe);
    WSACleanup();
    return 0;
}
