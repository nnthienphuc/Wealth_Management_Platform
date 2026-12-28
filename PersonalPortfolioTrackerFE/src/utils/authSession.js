export function saveAuthSession(session) {
  for (const name of ["token", "email", "fullName", "role"]) {
    localStorage.setItem(name, session[name]);
  }
}
