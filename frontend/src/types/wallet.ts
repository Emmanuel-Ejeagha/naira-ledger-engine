export type WalletTag = string | { value: string } | null;

export interface Wallet {
  id: string;
  userId: string;
  tag: WalletTag;
  kycLevel: string;
  isActive: boolean;
  createdAt: string;
}

export interface WalletBalance {
  walletId: string;
  balance: number;
  currency: string;
}