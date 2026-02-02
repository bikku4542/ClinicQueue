import React, { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import axios from 'axios';
import * as signalR from '@microsoft/signalr';
import { LogOut, Users, Clock, CalendarCheck, Calendar, RefreshCw } from 'lucide-react';
import StatsCard from '../components/StatsCard';
import AppointmentCard from '../components/AppointmentCard';
import QueueView from '../components/QueueView';

export default function Dashboard() {
    const [slots, setSlots] = useState([]);
    const [queue, setQueue] = useState([]);
    const [selectedDate, setSelectedDate] = useState(new Date().toISOString().split('T')[0]);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState(null);
    const [processing, setProcessing] = useState(false); // Prevent double-clicks
    const navigate = useNavigate();
    const username = localStorage.getItem('username');

    const fetchData = async () => {
        try {
            const token = localStorage.getItem('token');
            const headers = { Authorization: `Bearer ${token}` };

            const [slotsRes, queueRes] = await Promise.all([
                axios.get(`/api/dashboard/slots?date=${selectedDate}`, { headers }),
                axios.get('/api/dashboard/queue/live', { headers })
            ]);

            setSlots(slotsRes.data);
            setQueue(queueRes.data);
            setError(null);
        } catch (error) {
            console.error(error);
            setError(error.response?.data?.message || error.message || "Failed to connect to server");
            if (error.response?.status === 401) {
                handleLogout();
            }
        } finally {
            setLoading(false);
        }
    };

    useEffect(() => {
        fetchData();
    }, [selectedDate]);

    useEffect(() => {
        const connection = new signalR.HubConnectionBuilder()
            .withUrl('/hubs/dashboard')
            .withAutomaticReconnect()
            .build();

        connection.on('SlotBooked', () => {
            console.log('Real-time: Slot booked');
            fetchData();
        });

        connection.on('StatusChanged', () => {
            console.log('Real-time: Status changed');
            fetchData();
        });

        connection.on('QueueUpdated', () => {
            console.log('Real-time: Queue updated');
            fetchData();
        });

        connection.start()
            .then(() => console.log('Connected to SignalR'))
            .catch(err => console.error('SignalR connection error:', err));

        // Keep polling as fallback (every 60s instead of 30s)
        const interval = setInterval(fetchData, 60000);

        return () => {
            clearInterval(interval);
            connection.stop();
        };
    }, []);

    const handleStatusUpdate = async (id, action) => {
        if (processing) return; // Prevent double-clicks

        setProcessing(true);
        try {
            const token = localStorage.getItem('token');
            console.log(`[Dashboard] Updating status: ${action} for appointment ${id}`);

            const response = await axios.patch(`/api/dashboard/appointments/${id}/${action}`, {}, {
                headers: { Authorization: `Bearer ${token}` }
            });

            console.log('[Dashboard] Response:', response.data);

            // ✅ Check success field in response
            if (response.data.success === false) {
                console.error('[Dashboard] Backend returned error:', response.data.message);
                alert(response.data.message || 'Failed to update status');
                return;
            }

            // Success! Refresh data immediately
            console.log('[Dashboard] Status update successful:', response.data.message);
            await fetchData();
        } catch (error) {
            console.error('[Dashboard] Update failed:', error);
            console.error('[Dashboard] Error response:', error.response);

            // Better error messages
            if (error.response) {
                const msg = error.response.data?.message || error.response.statusText;
                alert(`Update failed: ${msg} (Status: ${error.response.status})`);
            } else if (error.request) {
                alert('Failed to update status - No response from server. Is the backend running on port 5000?');
            } else {
                alert(`Failed to update status - ${error.message}`);
            }
        } finally {
            setProcessing(false);
        }
    };

    const handleLogout = () => {
        localStorage.removeItem('token');
        localStorage.removeItem('username');
        navigate('/login');
    };

    // Calculate Stats from all patients across all batches
    const allPatients = slots.flatMap(slot => slot.patients || []);
    const stats = {
        total: allPatients.length,
        waiting: queue.length,
        completed: allPatients.filter(p => p.status === 'COMPLETED').length,
        noShow: allPatients.filter(p => p.status === 'NO_SHOW').length
    };

    const formatTimeRange = (startTimeStr) => {
        const start = new Date(startTimeStr);
        const end = new Date(start.getTime() + 10 * 60000); // Add 10 mins
        return `${start.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })} - ${end.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`;
    };

    return (
        <div className="min-h-screen bg-gray-50">
            {/* Navbar */}
            <nav className="bg-white border-b border-gray-200 px-6 py-4 flex justify-between items-center sticky top-0 z-10 shadow-sm">
                <div className="flex items-center gap-2">
                    <div className="w-8 h-8 bg-blue-600 rounded-lg flex items-center justify-center text-white font-bold">
                        CQ
                    </div>
                    <h1 className="text-xl font-bold text-gray-800">Clinic Queue</h1>
                </div>
                <div className="flex items-center gap-4">
                    <div className="flex items-center gap-2 bg-gray-50 border border-gray-200 rounded-lg px-3 py-1.5 ring-1 ring-blue-500/10">
                        <Calendar size={18} className="text-blue-600" />
                        <input
                            type="date"
                            value={selectedDate}
                            onChange={(e) => setSelectedDate(e.target.value)}
                            className="bg-transparent border-none outline-none text-sm font-semibold text-gray-700"
                        />
                    </div>
                    <span className="text-gray-500 text-sm hidden sm:inline">Welcome, <span className="font-semibold text-gray-800">{username}</span></span>
                    <button
                        onClick={fetchData}
                        className="p-2 hover:bg-gray-100 rounded-full text-gray-500 transition"
                        title="Refresh Data"
                    >
                        <RefreshCw size={20} />
                    </button>
                    <button
                        onClick={handleLogout}
                        className="flex items-center gap-2 text-red-600 hover:bg-red-50 px-3 py-2 rounded-lg transition text-sm font-medium"
                    >
                        <LogOut size={18} />
                        Sign Out
                    </button>
                </div>
            </nav>

            <main className="max-w-7xl mx-auto px-4 sm:px-6 py-8">
                {/* Stats Grid - Healthcare Theme */}
                <div className="grid grid-cols-1 md:grid-cols-4 gap-6 mb-8">
                    <StatsCard title="Total Appointments" value={stats.total} icon={CalendarCheck} color="bg-teal-500" />
                    <StatsCard title="In Queue" value={stats.waiting} icon={Users} color="bg-indigo-500" />
                    <StatsCard title="Completed" value={stats.completed} icon={Clock} color="bg-emerald-500" />
                    <StatsCard title="No Shows" value={stats.noShow} icon={LogOut} color="bg-rose-500" />
                </div>

                <div className="grid grid-cols-1 lg:grid-cols-3 gap-8">
                    {/* Main Content - Scrollable Slot Grid */}
                    <div className="lg:col-span-2">
                        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 mb-4">
                            <h2 className="text-lg font-bold text-gray-800">
                                {new Date(selectedDate).toDateString() === new Date().toDateString() ? "Today's" : new Date(selectedDate).toLocaleDateString('en-US', { day: 'numeric', month: 'short', year: 'numeric' })} Schedule
                            </h2>
                            <div className="text-xs text-gray-500 bg-gray-100 px-2 py-1 rounded">
                                30-Min Batches (9:00 AM - 6:00 PM)
                            </div>
                        </div>
                        {loading ? (
                            <div className="text-center py-12 text-gray-400">
                                <div className="animate-spin inline-block w-6 h-6 border-[3px] border-current border-t-transparent text-blue-600 rounded-full mb-2" role="status"></div>
                                <p>Loading schedule...</p>
                            </div>
                        ) : error ? (
                            <div className="bg-red-50 border border-red-200 text-red-700 p-8 rounded-lg text-center">
                                <p className="font-semibold mb-2">Error loading dashboard</p>
                                <p className="text-sm">{error}</p>
                                <button onClick={fetchData} className="mt-4 bg-red-600 text-white px-4 py-2 rounded-md hover:bg-red-700 transition text-sm">
                                    Try Again
                                </button>
                            </div>
                        ) : slots.length === 0 ? (
                            <div className="bg-gray-100 border border-dashed border-gray-300 p-12 rounded-lg text-center text-gray-500">
                                <Calendar size={48} className="mx-auto mb-4 opacity-20" />
                                <p>No slots found for this date.</p>
                            </div>
                        ) : (
                            // Scrollable batch container - chat style
                            <div className="h-[calc(100vh-280px)] overflow-y-auto pr-2 space-y-4 scroll-smooth"
                                style={{
                                    scrollbarWidth: 'thin',
                                    scrollbarColor: '#cbd5e1 #f1f5f9'
                                }}>
                                <style>{`
                                    /* Custom scrollbar for webkit browsers */
                                    .scroll-smooth::-webkit-scrollbar {
                                        width: 8px;
                                    }
                                    .scroll-smooth::-webkit-scrollbar-track {
                                        background: #f1f5f9;
                                        border-radius: 4px;
                                    }
                                    .scroll-smooth::-webkit-scrollbar-thumb {
                                        background: #cbd5e1;
                                        border-radius: 4px;
                                    }
                                    .scroll-smooth::-webkit-scrollbar-thumb:hover {
                                        background: #94a3b8;
                                    }
                                `}</style>
                                {slots.map((slot, index) => {
                                    const batchEnd = new Date(new Date(slot.time).getTime() + 30 * 60000);

                                    // Removed the filter that hid empty slots so user can see the schedule grid

                                    return (
                                        <div
                                            key={index}
                                            className={`rounded-lg border ${slot.isBooked
                                                ? 'bg-white border-blue-200 shadow-md'
                                                : 'bg-gray-50 border-gray-200'
                                                }`}
                                        >
                                            {/* Batch Header */}
                                            <div className="p-4 border-b border-gray-100 bg-gradient-to-r from-blue-50 to-blue-100/50">
                                                <div className="flex items-center justify-between">
                                                    <div className="flex items-center gap-3">
                                                        <Clock className={slot.isBooked ? 'text-blue-600' : 'text-gray-400'} size={20} />
                                                        <span className="font-mono text-base font-bold text-gray-800">
                                                            {new Date(slot.time).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}
                                                            {' '}- {' '}
                                                            {batchEnd.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}
                                                        </span>
                                                    </div>
                                                    <div className="flex items-center gap-2">
                                                        {slot.isBooked && (
                                                            <span className="bg-blue-50 text-blue-700 border-2 border-blue-600 px-3 py-1 rounded-full text-xs font-bold">
                                                                {slot.bookingsInBatch}/{slot.maxBookingsPerBatch} Patients
                                                            </span>
                                                        )}
                                                    </div>
                                                </div>
                                            </div>

                                            {/* Patient List - Horizontal Scrollable */}
                                            {slot.isBooked && slot.patients && slot.patients.length > 0 && (
                                                <div className="p-4 overflow-x-auto">
                                                    <div className="flex lg:grid lg:grid-cols-5 gap-3 min-w-max lg:min-w-0">
                                                        {slot.patients.map((patient, pIndex) => {
                                                            const queueEntry = queue.find(q => q.appointmentId === patient.appointmentId);
                                                            return (
                                                                <div key={patient.appointmentId} className="min-w-[280px] lg:min-w-0">
                                                                    <AppointmentCard
                                                                        appointment={{
                                                                            id: patient.appointmentId,
                                                                            patientName: patient.patientName,
                                                                            phoneNumber: patient.phoneNumber,
                                                                            slotTime: slot.time,
                                                                            status: patient.status,
                                                                            doctorName: patient.doctorName,
                                                                            specialty: patient.specialty,
                                                                            queuePosition: queueEntry?.position || 0
                                                                        }}
                                                                        onStatusUpdate={handleStatusUpdate}
                                                                        disabled={processing}
                                                                    />
                                                                </div>
                                                            );
                                                        })}
                                                    </div>
                                                </div>
                                            )}

                                            {/* Empty Slot Message */}
                                            {!slot.isBooked && (
                                                <div className="p-8 text-center text-gray-400">
                                                    <p className="text-sm">No bookings yet</p>
                                                </div>
                                            )}
                                        </div>
                                    );
                                })}
                            </div>
                        )}
                    </div>

                    {/* Sidebar - Live Queue */}
                    <div className="lg:col-span-1">
                        <QueueView queue={queue} onRefresh={fetchData} />
                    </div>
                </div>
            </main>
        </div>
    );
}
