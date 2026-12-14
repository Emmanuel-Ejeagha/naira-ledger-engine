import { useEffect, useState, type ReactNode } from 'react';
import * as signalR from '@microsoft/signalr';
import { toast } from 'sonner';
import { useAuthStore } from '@/stores/authStore';
import { useNotificationStore } from '@/stores/notificationStore';
import { SignalRContext } from './SignalRContext';

export default function SignalRProvider({ children }: { children: ReactNode }) {
  const token = useAuthStore((s) => s.accessToken);
  const emailConfirmed = useAuthStore((s) => s.emailConfirmed);
  const addNotification = useNotificationStore((s) => s.addNotification);
  const [isConnected, setIsConnected] = useState(false);
  const [connection, setConnection] = useState<signalR.HubConnection | null>(null);

  useEffect(() => {
    if (!token || !emailConfirmed) return;

    let disposed = false;
    const hubConnection = new signalR.HubConnectionBuilder()
      .withUrl(`${import.meta.env.VITE_HUB_URL || '/hubs/notifications'}?access_token=${token}`, {
        transport: signalR.HttpTransportType.LongPolling,
      })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    hubConnection.on('ReceiveNotification', (message: string) => {
      toast(message, {
        style: { color: 'var(--success)', fontWeight: 500 },
      });
      addNotification(message);
    });

    hubConnection.onreconnecting(() => setIsConnected(false));
    hubConnection.onreconnected(() => setIsConnected(true));
    hubConnection.onclose(() => setIsConnected(false));

    hubConnection.start()
      .then(() => {
        if (disposed) return;
        setConnection(hubConnection);
        setIsConnected(true);
      })
      .catch((error: unknown) => {
        if (!disposed) console.error(error);
      });

    return () => {
      disposed = true;
      void hubConnection.stop();
      setConnection(null);
      setIsConnected(false);
    };
  }, [token, emailConfirmed, addNotification]);

  return (
    <SignalRContext.Provider value={{ isConnected, connection }}>
      {children}
    </SignalRContext.Provider>
  );
}
