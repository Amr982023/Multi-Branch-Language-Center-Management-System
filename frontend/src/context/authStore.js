// src/context/authStore.js
import { create } from "zustand";
import { persist } from "zustand/middleware";

function parsePermissions(permissions) {
  if (typeof permissions === "number" && !isNaN(permissions))
    return permissions;
  if (typeof permissions === "string") {
    const n = parseInt(permissions, 10);
    return isNaN(n) ? 0 : n;
  }
  return 0;
}

// ── Trust the SIGNED token, not the editable localStorage copy ────────────────
// localStorage can be edited by anyone with dev-tools, so the persisted `user`
// object (roleName / permissions) must never be trusted on its own. On every
// reload we re-derive role, permissions, branchId and userId from the JWT claims.
// This does not "verify" the token (only the server can — it holds the key); it
// guarantees the UI shows exactly what the server will enforce. A forged or edited
// token is rejected by the API with a 401, and api.js then logs the user out.
const ROLE_CLAIM =
  "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

function decodeJwt(token) {
  try {
    const part = String(token).split(".")[1];
    const b64 = part
      .replace(/-/g, "+")
      .replace(/_/g, "/")
      .padEnd(Math.ceil(part.length / 4) * 4, "=");
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    return JSON.parse(new TextDecoder().decode(bytes));
  } catch {
    return null;
  }
}

function syncWithToken(state) {
  const claims = state.token ? decodeJwt(state.token) : null;
  const expired = !!claims?.exp && claims.exp * 1000 <= Date.now();

  // Missing, unreadable or expired token -> signed out.
  if (!claims || expired) {
    return { ...state, user: null, token: null, branchId: null, userId: null };
  }

  const roles = [].concat(claims[ROLE_CLAIM] ?? claims.role ?? []);
  const roleName = roles.includes("Super Admin")
    ? "Super Admin"
    : roles[0] || "";
  const branchId = claims.branchId ?? state.branchId;
  const userId = claims.sub ?? state.userId;

  return {
    ...state,
    branchId,
    userId,
    user: state.user
      ? {
          ...state.user, // display-only fields (name, email) stay as stored
          id: userId,
          branchId,
          roleName,
          permissions: parsePermissions(claims.permissions),
        }
      : state.user,
  };
}

export const useAuthStore = create(
  persist(
    (set) => ({
      user: null,
      token: null,
      // ✅ branchId and userId stored as PLAIN state fields (not getters)
      // so that const { branchId } = useAuthStore() works in every page
      branchId: null,
      userId: null,

      // Called by Login.jsx as: setAuth(token, authData)
      setAuth(token, authData) {
        const permBits = parsePermissions(authData.permissions);
        set({
          token,
          branchId: authData.branchId ?? null,
          userId: authData.userId ?? null,
          user: {
            id: authData.userId,
            name: authData.name,
            email: authData.email,
            roleName: authData.roleName,
            permissions: permBits,
            branchId: authData.branchId,
            expiresAt: authData.expiresAt,
          },
        });
      },

      // Alternative: login(fullApiResponse)
      login(apiResponse) {
        const {
          token,
          userId,
          name,
          email,
          roleName,
          permissions,
          branchId,
          expiresAt,
        } = apiResponse;
        const permBits = parsePermissions(permissions);
        set({
          token,
          branchId: branchId ?? null,
          userId: userId ?? null,
          user: {
            id: userId,
            name,
            email,
            roleName,
            permissions: permBits,
            branchId,
            expiresAt,
          },
        });
      },

      logout() {
        set({ user: null, token: null, branchId: null, userId: null });
      },
    }),
    {
      name: "lingua-auth",
      // Runs when the stored state is loaded: overwrite anything security-relevant
      // with what the token actually says (see syncWithToken above).
      merge: (persisted, current) =>
        syncWithToken({ ...current, ...(persisted || {}) }),
      // Persist everything needed to restore full session on reload
      partialize: (state) => ({
        user: state.user,
        token: state.token,
        branchId: state.branchId,
        userId: state.userId,
      }),
    },
  ),
);
