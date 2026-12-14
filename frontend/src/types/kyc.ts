export interface KycInfo {
  kycLevel: string | number;
  canSubmit: boolean;
}

export interface SubmitKycRequest {
  walletId: string;
  fullName: string;
  idNumber: string;
  idType: string;
}