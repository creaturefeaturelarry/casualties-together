using System;
using System.Text;

namespace Together;

// mpverbose only. one summary a second, plus a line when a shove is dropped.
internal static class NetTrace {
    static readonly int[] sendN = new int[256];
    static readonly int[] sendB = new int[256];
    static readonly int[] recvN = new int[256];
    static readonly int[] recvB = new int[256];
    static readonly bool[] picked = new bool[256];

    static int paceMaxDepth;
    static int paceMaxWaitMs;
    static int paceSlow;
    static int poseDrop;
    static int pushSend;
    static int pushApply;
    static int pushReject;
    static int chunkMis;
    static int chunkQueue;
    static int chunkCool;
    static int chunkDrop;
    static int chunkDepth;
    static double next;
    static double lastWorldRecv;

    public static void Sent(byte id, int bytes) {
        if (!log.verbose || bytes <= 0)
            return;
        sendN[id]++;
        sendB[id] += bytes;
    }

    public static void Recv(byte id, int bytes) {
        if (!log.verbose || bytes <= 0)
            return;
        recvN[id]++;
        recvB[id] += bytes;
        if (id == (byte)NetmsgId.LiteEntitySystem)
            lastWorldRecv = UnityEngine.Time.realtimeSinceStartupAsDouble;
    }

    public static void Pace(int depth, int waitMs) {
        if (!log.verbose)
            return;
        if (depth > paceMaxDepth)
            paceMaxDepth = depth;
        if (waitMs > paceMaxWaitMs)
            paceMaxWaitMs = waitMs;
        if (waitMs >= 50)
            paceSlow++;
    }

    public static void PoseDropped() {
        if (log.verbose)
            poseDrop++;
    }

    public static void Push(bool applied) {
        if (!log.verbose)
            return;
        if (applied)
            pushApply++;
        else
            pushReject++;
    }

    public static void PushSent() {
        if (log.verbose)
            pushSend++;
    }

    public static void Chunk(int mismatch, int queued, int cooled, int dropped, int depth) {
        if (!log.verbose)
            return;
        chunkMis += mismatch;
        chunkQueue += queued;
        chunkCool += cooled;
        chunkDrop += dropped;
        chunkDepth = depth;
    }

    public static void Flush() {
        if (!log.verbose)
            return;
        double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
        if (now < next)
            return;
        next = now + 1.0;

        int sendMsgs = 0, sendBytes = 0, recvMsgs = 0, recvBytes = 0;
        for (int i = 0; i < 256; i++) {
            sendMsgs += sendN[i];
            sendBytes += sendB[i];
            recvMsgs += recvN[i];
            recvBytes += recvB[i];
        }

        var sb = new StringBuilder(256);
        sb.Append("net ");
        sb.Append(Net.IsServer ? "host" : "client");
        sb.Append(" out=").Append(sendMsgs).Append('/').Append(sendBytes / 1024).Append("KB");
        sb.Append(" in=").Append(recvMsgs).Append('/').Append(recvBytes / 1024).Append("KB");
        sb.Append(" paceDepth=").Append(paceMaxDepth);
        sb.Append(" paceWaitMs=").Append(paceMaxWaitMs);
        sb.Append(" paceSlow=").Append(paceSlow);
        sb.Append(" poseDrop=").Append(poseDrop);
        sb.Append(" push=").Append(pushSend).Append(" ok/").Append(pushApply).Append(" no/").Append(pushReject);
        sb.Append(" chunk mis=").Append(chunkMis);
        sb.Append(" q=").Append(chunkQueue);
        sb.Append(" cool=").Append(chunkCool);
        sb.Append(" drop=").Append(chunkDrop);
        sb.Append(" depth=").Append(chunkDepth);
        sb.Append(' ').Append(SteamQueueLine());
        log.l(sb.ToString());
        if (Net.TryGetSteamTransport(out TransportSteamworks steamWait))
            steamWait.TraceWaits();
        if (!Net.IsServer && lastWorldRecv > 0) {
            int gapMs = (int)((now - lastWorldRecv) * 1000.0);
            if (gapMs >= 1000)
                log.l("net gap ms=" + gapMs + " " + SteamQueueLine());
        }

        sb.Clear();
        sb.Append("net msg");
        int shown = 0;
        Array.Clear(picked, 0, picked.Length);
        for (int n = 0; n < 8; n++) {
            int best = -1;
            int bestB = 0;
            for (int i = 0; i < 256; i++) {
                if (picked[i])
                    continue;
                int b = sendB[i] + recvB[i];
                if (b > bestB) {
                    bestB = b;
                    best = i;
                }
            }
            if (best < 0 || bestB == 0)
                break;
            picked[best] = true;
            shown++;
            sb.Append(' ');
            sb.Append(Net.ByteMsgIdToName((byte)best));
            sb.Append(" s=").Append(sendN[best]).Append('/').Append(sendB[best] / 1024).Append("KB");
            sb.Append(" r=").Append(recvN[best]).Append('/').Append(recvB[best] / 1024).Append("KB");
        }
        if (shown > 0)
            log.l(sb.ToString());
        LiteEntitySystem.DiffTrace.Write(s => log.l(s));

        Array.Clear(sendN, 0, sendN.Length);
        Array.Clear(sendB, 0, sendB.Length);
        Array.Clear(recvN, 0, recvN.Length);
        Array.Clear(recvB, 0, recvB.Length);
        paceMaxDepth = 0;
        paceMaxWaitMs = 0;
        paceSlow = 0;
        poseDrop = 0;
        pushSend = 0;
        pushApply = 0;
        pushReject = 0;
        chunkMis = 0;
        chunkQueue = 0;
        chunkCool = 0;
        chunkDrop = 0;
    }

    static string SteamQueueLine() {
        if (!Net.TryGetSteamTransport(out TransportSteamworks steam))
            return "steam=off";
        return steam.TraceQueues();
    }
}
