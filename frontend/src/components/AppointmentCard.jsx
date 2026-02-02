import React from 'react';
import { Clock, User, Phone, MoreHorizontal, CheckCircle, Calendar, UserCheck, Stethoscope, XCircle } from 'lucide-react';

const QUEUE_STATUS_COLORS = {
    BOOKED: 'bg-blue-100 text-blue-700 border-blue-300',
    ARRIVED: 'bg-yellow-100 text-yellow-700 border-yellow-300',
    IN_QUEUE: 'bg-purple-100 text-purple-700 border-purple-300',
    IN_CONSULTATION: 'bg-green-100 text-green-700 border-green-300',
    COMPLETED: 'bg-green-50 text-green-600 border-green-400',
    NO_SHOW: 'bg-red-100 text-red-700 border-red-300',
};

const STATUS_ICONS = {
    BOOKED: Calendar,
    ARRIVED: UserCheck,
    IN_QUEUE: Clock,
    IN_CONSULTATION: Stethoscope,
    COMPLETED: CheckCircle,
    NO_SHOW: XCircle,
};

const STATUS_LABELS = {
    BOOKED: 'Booked',
    ARRIVED: 'Arrived',
    IN_QUEUE: 'In Queue',
    IN_CONSULTATION: 'Consulting',
    COMPLETED: 'Done',
    NO_SHOW: 'No Show',
};

const AppointmentCard = ({ appointment, onStatusUpdate, disabled }) => {
    const formatTime = (timeStr) => {
        return new Date(timeStr).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    };

    const StatusIcon = STATUS_ICONS[appointment.status] || Calendar;

    return (
        <div className="bg-white p-4 rounded-lg shadow-sm border border-gray-100 hover:shadow-md transition-shadow">
            {/* Header with Queue Position */}
            <div className="flex items-center gap-2 mb-3">
                {appointment.queuePosition > 0 && (
                    <span className="bg-purple-600 text-white px-2 py-1 rounded-full text-xs font-bold">
                        #{appointment.queuePosition}
                    </span>
                )}
            </div>

            {/* Patient Info */}
            <div className="mb-3">
                <h3 className="font-semibold text-gray-800 flex items-center gap-2">
                    <User size={16} className="text-gray-400" />
                    {appointment.patientName}
                </h3>
                <p className="text-gray-500 text-sm flex items-center gap-2 mt-1">
                    <Phone size={14} />
                    {appointment.phoneNumber}
                </p>
            </div>

            {/* Specialty & Doctor */}
            <div className="mb-3 space-y-1">
                {appointment.specialty && (
                    <div className="text-xs font-medium text-blue-600 bg-blue-50 px-2 py-0.5 rounded flex items-center gap-1 w-fit">
                        <Stethoscope size={12} />
                        {appointment.specialty}
                    </div>
                )}
                {appointment.doctorName && (
                    <div className="text-xs text-gray-600 flex items-center gap-1">
                        <User size={12} className="text-gray-400" />
                        Dr. {appointment.doctorName}
                    </div>
                )}
            </div>

            {/* Status Indicator Row */}
            <div className="mb-4">
                <div className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg border ${QUEUE_STATUS_COLORS[appointment.status] || 'bg-gray-100'}`}>
                    <StatusIcon size={14} className="flex-shrink-0" />
                    <span className="text-xs font-semibold">{STATUS_LABELS[appointment.status]}</span>
                </div>
            </div>

            <div className="flex gap-2 flex-wrap">
                {appointment.status === 'BOOKED' && (
                    <button
                        onClick={() => onStatusUpdate(appointment.id, 'arrive')}
                        disabled={disabled}
                        className={`flex-1 text-white text-xs py-2 px-3 rounded-md font-medium transition ${disabled
                            ? 'bg-gray-400 cursor-not-allowed'
                            : 'bg-yellow-500 hover:bg-yellow-600'
                            }`}
                    >
                        {disabled ? 'Processing...' : 'Mark Arrived'}
                    </button>
                )}

                {appointment.status === 'IN_QUEUE' && (
                    <button
                        onClick={() => onStatusUpdate(appointment.id, 'start-consultation')}
                        disabled={disabled}
                        className={`flex-1 text-white text-xs py-2 px-3 rounded-md font-medium transition ${disabled
                            ? 'bg-gray-400 cursor-not-allowed'
                            : 'bg-green-600 hover:bg-green-700'
                            }`}
                    >
                        {disabled ? 'Processing...' : 'Start Consult'}
                    </button>
                )}

                {appointment.status === 'IN_CONSULTATION' && (
                    <button
                        onClick={() => onStatusUpdate(appointment.id, 'complete')}
                        disabled={disabled}
                        className={`flex-1 text-white text-xs py-2 px-3 rounded-md font-medium transition flex items-center justify-center gap-1.5 ${disabled
                            ? 'bg-gray-400 cursor-not-allowed'
                            : 'bg-green-600 hover:bg-green-700'
                            }`}
                    >
                        <CheckCircle size={16} />
                        {disabled ? 'Processing...' : 'Complete'}
                    </button>
                )}

                {['BOOKED', 'ARRIVED', 'IN_QUEUE'].includes(appointment.status) && (
                    <button
                        onClick={() => onStatusUpdate(appointment.id, 'no-show')}
                        disabled={disabled}
                        className={`flex-1 text-xs py-2 px-3 rounded-md font-medium transition ${disabled
                            ? 'bg-gray-200 text-gray-400 cursor-not-allowed'
                            : 'bg-red-100 hover:bg-red-200 text-red-600'
                            }`}
                    >
                        {disabled ? 'Processing...' : 'No Show'}
                    </button>
                )}
            </div>
        </div>
    );
};

export default AppointmentCard;
