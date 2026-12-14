import apiClient from './client';
import type { KycInfo, SubmitKycRequest } from '@/types/kyc';

interface WalletKycResponse {
  kycLevel: KycInfo['kycLevel'];
}

export const getKycStatus = (walletId: string, token: string) =>
  apiClient.get<WalletKycResponse>(`/wallets/${walletId}`, {
    headers: {
      Authorization: `Bearer ${token}`,
    },
  }).then((res) => ({
    kycLevel: res.data.kycLevel,
    canSubmit: res.data.kycLevel === 'Unverified' || res.data.kycLevel === 0,
  }));

export const submitKyc = (data: SubmitKycRequest) =>
  apiClient.post('/kyc/submit', data);