let pass = null

export const savePass = (value, expiresAt) => (pass = { value, expiresAt })
export const clearPass = () => (pass = null)
export function admissionHeaders() {
  return pass && new Date(pass.expiresAt).getTime() - Date.now() > 5000 ? { 'X-Admission-Pass': pass.value } : {}
}
