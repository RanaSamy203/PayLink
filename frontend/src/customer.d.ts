import type React from "react";

declare module "./context/AuthContext" {
  export function AuthProvider(props: { children: React.ReactNode }): React.ReactElement;
  export function useAuth(): {
    user: any;
    setUser: (user: any) => void;
    loading: boolean;
    login: (credentials: any) => Promise<any>;
    register: (details: any) => Promise<any>;
    logout: () => Promise<void>;
  };
}

declare module "./CustomerApp" {
  const CustomerApp: React.ComponentType;
  export default CustomerApp;
}
