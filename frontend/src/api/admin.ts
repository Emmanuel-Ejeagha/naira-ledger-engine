import apiClient from './client';

export interface PendingKycWallet {
  id: string;
  userId: string | { value: string };
  tag: string | null;
  kycLevel: string;
  createdAt: string;
  kycFullName?: string;
  kycIdNumber?: string;
  kycIdType?: string;
}

export const getPendingKycWallets = () =>
  apiClient.get<PendingKycWallet[]>('/admin/kyc/pending').then((res) => res.data);

export const approveKyc = (walletId: string) =>
  apiClient.post(`/admin/kyc/approve/${walletId}`).then((res) => res.data);

export const rejectKyc = (walletId: string) =>
  apiClient.post(`/admin/kyc/reject/${walletId}`).then((res) => res.data);

export interface ReversalResponse {
  reversalTransactionId: string;
}

export const reverseTransaction = (transactionId: string) =>
  apiClient.post<ReversalResponse>(`/admin/transactions/${transactionId}/reverse`).then((res) => res.data);