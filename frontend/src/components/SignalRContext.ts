import { createContext, useContext } from 'react';
import type { HubConnection } from '@microsoft/signalr';

export interface SignalRContextType {
  isConnected: boolean;
  connection: HubConnection | null;
}

export const SignalRContext = createContext<SignalRContextType>({
  isConnected: false,
  connection: null,
});

export const useSignalRContext = () => useContext(SignalRContext);
