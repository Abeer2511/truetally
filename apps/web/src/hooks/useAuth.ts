import { useMockData } from '../context/MockDataContext';

export const useAuth = () => {
  const { user, login, logout, updateUserProfile } = useMockData();

  return {
    user,
    isAuthenticated: !!user,
    login,
    logout,
    updateUserProfile,
  };
};
