using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

sealed class BotRcon : IDisposable
{
    TcpClient client;
    TcpClient bootstrapClient;
    NetworkStream stream;
    BinaryReader reader;
    BinaryReader bootstrapReader;

    public BotRcon(int port, string password) : this(new IPEndPoint(IPAddress.Loopback, port), password) { }

    public BotRcon(IPEndPoint endpoint, string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException("В профиле отсутствует AdminPassword.");
        try
        {
            Connect(endpoint);
            const string notification = "RCON NOTIFY:";
            var greeting = Read(4500, "HELLO:", notification);
            string redirect = greeting.FirstOrDefault(line => line.StartsWith(notification, StringComparison.Ordinal));
            if (redirect != null)
            {
                string[] fields = redirect.Substring(notification.Length).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int port;
                if (fields.Length < 1 || !int.TryParse(fields[0], out port) || port < 1 || port > 65535 || port == endpoint.Port)
                    throw new IOException("Сервер сообщил неверный второй порт RCON.");
                bootstrapClient = client;
                bootstrapReader = reader;
                client = null;
                reader = null;
                Connect(new IPEndPoint(endpoint.Address, port));
                greeting = Read(4500, "HELLO:");
            }
            if (!greeting.Any(line => line.StartsWith("HELLO:", StringComparison.Ordinal)))
                throw new IOException("Сервер RCON ещё запускается.");

            string hash;
            using (var sha = SHA1.Create())
                hash = BitConverter.ToString(sha.ComputeHash(Encoding.GetEncoding(28591).GetBytes(password))).Replace('-', ' ');
            Send("PASS: \"" + hash + "\"");
            var auth = Read(3200, "AUTH:");
            if (!auth.Any(line => line.Equals("AUTH: true", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Сервер RCON отклонил авторизацию.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void Connect(IPEndPoint endpoint)
    {
        client = new TcpClient();
        var connecting = client.BeginConnect(endpoint.Address, endpoint.Port, null, null);
        using (var handle = connecting.AsyncWaitHandle)
            if (!handle.WaitOne(1800)) throw new IOException("Сервер RCON не ответил на подключение.");
        client.EndConnect(connecting);
        client.ReceiveTimeout = 1500;
        client.SendTimeout = 1500;
        stream = client.GetStream();
        reader = new BinaryReader(stream);
    }

    public void Send(string command, string type = "CT")
    {
        byte[] body = Encoding.UTF8.GetBytes(command);
        byte[] data = new byte[6 + body.Length];
        data[0] = (byte)type[0];
        data[1] = (byte)type[1];
        Buffer.BlockCopy(BitConverter.GetBytes(IPAddress.HostToNetworkOrder(body.Length)), 0, data, 2, 4);
        Buffer.BlockCopy(body, 0, data, 6, body.Length);
        stream.Write(data, 0, data.Length);
    }

    public List<string> Read(int milliseconds, params string[] stopPrefixes)
    {
        var messages = new List<string>();
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < milliseconds)
        {
            if (!stream.DataAvailable)
            {
                if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                    throw new IOException("Сервер закрыл подключение RCON.");
                Thread.Sleep(20);
                continue;
            }
            byte[] header = reader.ReadBytes(7);
            if (header.Length != 7) throw new IOException("Неполный заголовок RCON.");
            int length = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(header, 3));
            if (length < 0 || length > 262144) throw new IOException("Ответ RCON имеет неверный размер.");
            byte[] body = reader.ReadBytes(length);
            if (body.Length != length) throw new IOException("Неполный ответ RCON.");
            string text = Encoding.UTF8.GetString(body).TrimEnd('\0','\r','\n');
            messages.Add(text);
            if (stopPrefixes != null && stopPrefixes.Any(prefix => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) break;
        }
        return messages;
    }

    public void Dispose()
    {
        if (reader != null) { reader.Dispose(); reader = null; }
        if (client != null) { client.Dispose(); client = null; }
        if (bootstrapReader != null) { bootstrapReader.Dispose(); bootstrapReader = null; }
        if (bootstrapClient != null) { bootstrapClient.Dispose(); bootstrapClient = null; }
    }

    internal static string[] PlayerFields(string message)
    {
        if (!message.StartsWith("PLAYER:", StringComparison.OrdinalIgnoreCase)) return null;
        // Empty clan lines are part of the player record.
        string[] fields = message.Substring(7).TrimStart(' ').Replace("\r", "").Split('\n');
        return fields.Length >= 4 ? fields : null;
    }
}
