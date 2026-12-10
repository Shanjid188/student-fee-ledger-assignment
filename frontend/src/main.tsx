import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { HashRouter, Navigate, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { BranchProvider } from './state/BranchContext';
import Layout from './components/Layout';
import Setup from './pages/Setup';
import Admission from './pages/Admission';
import Students from './pages/Students';
import StudentDetails from './pages/StudentDetails';
import Collection from './pages/Collection';
import DueReportPage from './pages/DueReport';
import './styles.css';

const qc = new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } });

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={qc}>
      <HashRouter>
        <BranchProvider>
          <Routes>
            <Route element={<Layout />}>
              <Route index element={<Navigate to="/students" replace />} />
              <Route path="students" element={<Students />} />
              <Route path="students/:id" element={<StudentDetails />} />
              <Route path="admission" element={<Admission />} />
              <Route path="collection" element={<Collection />} />
              <Route path="due" element={<DueReportPage />} />
              <Route path="setup" element={<Setup />} />
              <Route path="*" element={<p className="empty">That page does not exist. Use the menu above.</p>} />
            </Route>
          </Routes>
        </BranchProvider>
      </HashRouter>
    </QueryClientProvider>
  </StrictMode>,
);
