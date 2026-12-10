export interface Branch { id: number; code: string; name: string; createdAt: string }
export interface Course { id: number; name: string; fee: number }
export interface Program { id: number; name: string; createdAt: string; courses: Course[] }
export interface CourseLine { courseId: number; name: string; fee: number; discountAmount: number; payableAmount: number }
export interface Preview { courses: CourseLine[]; totalFee: number; totalDiscount: number; totalPayable: number }
export interface Ref { id: number; name: string }
export interface Reversal { id: number; reason: string; reversedAt: string; amount: number }
export interface Payment {
  id: number; receiptNumber: string; branch: Ref; amount: number; method: string
  receivedAt: string; createdAt: string; status: string; reversal?: Reversal | null
}
export interface StudentReversal {
  id: number; paymentId: number; receiptNumber: string; amount: number; reason: string; reversedAt: string; branch: Ref
}
export interface StudentDetail {
  id: number; name: string; mobile: string; branch: Ref; program: Ref; discountPercent: number; admittedAt: string
  courses: CourseLine[]; totalFee: number; totalDiscount: number; totalPayable: number; totalPaid: number; totalDue: number
  payments?: Payment[]; reversals?: StudentReversal[]
}
export interface StudentListItem {
  id: number; name: string; mobile: string; branch: Ref; program: Ref; totalPayable: number; totalPaid: number; totalDue: number
}
export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number }
export interface CollectionReport {
  branch: { id: number; code: string; name: string }; date: string; timeZone: string
  payments: { paymentId: number; receiptNumber: string; studentId: number; studentName: string; amount: number; method: string; receivedAt: string }[]
  reversals: { reversalId: number; paymentId: number; receiptNumber: string; studentId: number; studentName: string; amount: number; reason: string; reversedAt: string; originalReceivedAt: string }[]
  summary: { paymentCount: number; grossCollected: number; reversalCount: number; reversedAmount: number; netCollection: number; byMethod: { method: string; amount: number; count: number }[] }
}
export interface DueReport {
  branch: { id: number; code: string; name: string }
  programs: { programId: number; programName: string; studentCount: number; totalPayable: number; totalPaid: number; totalDue: number }[]
  grandTotal: { studentCount: number; totalPayable: number; totalPaid: number; totalDue: number }
  generatedAt: string
}
export interface AdmitInput { name: string; mobile: string; branchId: number; programId: number; courseIds: number[]; discountPercent: number }
