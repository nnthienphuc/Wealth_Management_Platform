import { Routes, Route, Navigate } from "react-router-dom";
import { ToastContainer } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";

// --- Auth Features ---
import LandingPage from "./components/features/landing/LandingPage";
import SecuritySettingsPage from "./components/features/auth/SecuritySettingsPage";

// --- Portfolio Features ---
import InvestorHomePage from "./components/features/portfolio/InvestorHomePage";
import TickerPage from "./components/features/portfolio/TickerPage";
import AccountsPage from "./components/features/portfolio/AccountPage";
import HoldingsPage from "./components/features/portfolio/HoldingsPage";
import TransactionPage from "./components/features/portfolio/TransactionPage";
import TickerTypePage from "./components/features/portfolio/TickerTypePage";

// --- Shared Components & Layouts ---
import PrivateRoute from "./components/shared/PrivateRoute";
import AdminRoute from "./components/shared/AdminRoute";
import InvestorLayout from "./components/shared/InvestorLayout";

function App() {
  return (
    <>
      <Routes>
        <Route path="/" element={<LandingPage />} />
        <Route path="/landing" element={<LandingPage />} />
        {["login", "register", "forgot-password", "activate", "confirm-reset-password"].map((path) => (
          <Route key={path} path={`/${path}`} element={<Navigate to="/?signin=1" replace />} />
        ))}

        {/* Protected investor routes */}
        <Route
          path="/investor"
          element={
            <PrivateRoute>
              <InvestorLayout />
            </PrivateRoute>
          }
        >
          <Route index element={<InvestorHomePage />} />
          <Route path="settings/security" element={<SecuritySettingsPage />} />
          <Route path="change-password" element={<Navigate to="/investor" replace />} />
          <Route path="tickers" element={<TickerPage />} />
          <Route
            path="ticker-types"
            element={
              <AdminRoute>
                <TickerTypePage />
              </AdminRoute>
            }
          />
          <Route path="accounts" element={<AccountsPage />} />
          <Route path="holdings" element={<HoldingsPage />} />
          <Route path="transactions" element={<TransactionPage />} />
        </Route>

        {/* Default route */}
        <Route path="*" element={<Navigate to="/login" replace />} />
      </Routes>

      <ToastContainer position="top-right" autoClose={3000} limit={3} />
    </>
  );
}

export default App;
